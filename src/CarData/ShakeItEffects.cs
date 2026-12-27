using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows;
using SimHub.Plugins;
using SimHub.Plugins.DataPlugins.ShakeItV3;
using SimHub.Plugins.DataPlugins.ShakeItV3.EffectsContainers;
using SimHub.Plugins.DataPlugins.ShakeItV3.Filters;
using SimHub.Plugins.DataPlugins.ShakeItV3.Outputs.Audio;
using SimHub.Plugins.DataPlugins.ShakeItV3.Settings;
using SimHub.Plugins.OutputPlugins.Dash.GLCDTemplating;
using SimHub.Plugins.Styles;
using WoteverCommon;
using WoteverLocalization;

namespace User.CarDataPlugin
{
    /// <summary>Effects the plugin can set up in ShakeIt.</summary>
    public enum EffectKind { EngineVibration, EngineStart, FuelPump, RoadVibration, Curbs, GearShift }

    public enum EffectState
    {
        /// <summary>ShakeIt or its profile is not available.</summary>
        Unavailable,
        Missing,
        /// <summary>Set up, but moved out of the class gain group in ShakeIt.</summary>
        Outside,
        /// <summary>The formulas in ShakeIt differ from those of the plugin.</summary>
        Outdated,
        Ready,
        /// <summary>Set up, but the effect or one of its groups is switched off in ShakeIt.</summary>
        Off
    }

    public enum EffectSetupResult { Unchanged, Created, Updated }

    /// <summary>State of the current ShakeIt profile for the UI.</summary>
    public sealed class ShakeItStatus
    {
        public bool IsAvailable { get; set; }
        public string ProfileName { get; set; } = "";
        /// <summary>Name of the class gain group in the current profile, null if there is none yet.</summary>
        public string GroupName { get; set; }
        public Dictionary<EffectKind, EffectState> Effects { get; } = new Dictionary<EffectKind, EffectState>();
        /// <summary>Kinds for which the profile contains another active effect that is not from the plugin.</summary>
        public HashSet<EffectKind> Similar { get; } = new HashSet<EffectKind>();
    }

    /// <summary>
    /// Sets up the effects of the plugin in ShakeIt Bass Shakers and controls the gain of their group.
    /// SimHub multiplies the gain of an effect by the gains of all groups around it, so the group applies the
    /// class gain to every effect inside. The plugin only creates, updates and deletes its own effects, which it recognizes by
    /// fixed IDs; all other effects in the profile are never changed. SimHub does not document these classes: after an update of SimHub they may
    /// have changed, so callers must expect exceptions. All methods must be called on the UI thread.
    /// </summary>
    public static class ShakeItEffects
    {
        /// <summary>Identifies the group in every profile, also after renaming, moving or copying the profile.</summary>
        public static readonly Guid GroupId = new Guid("c0a7da7a-ef5e-4c7a-9a1e-c1a55ba10001");

        public const string GroupName = "Car Data & Effects";

        /// <summary>Name of the group up to version 0.7.4.</summary>
        private const string OldGroupName = "Car Data & Effects – Class Gain";

        private const string Mono = "Mono";
        private const string LeftRight = "Left/Right";

        /// <summary>IDs and names of the effects. Never change an ID, otherwise existing effects are no longer recognized.</summary>
        private static readonly Dictionary<EffectKind, Definition> Definitions = new Dictionary<EffectKind, Definition>
        {
            { EffectKind.EngineVibration, new Definition("c0a7da7a-ef5e-4c7a-9a1e-c1a55ba10011", "Engine Vibration")
                { Gain = FormulaGenerator.GainResourceName, Frequency = FormulaGenerator.FrequencyResourceName } },
            { EffectKind.EngineStart, new Definition("c0a7da7a-ef5e-4c7a-9a1e-c1a55ba10012", "Engine Start")
                { Gain = "engine-start-gain.js", Frequency = "engine-start-frequency.js", FrequencySetup = "engine-start-setup.js" } },
            { EffectKind.FuelPump, new Definition("c0a7da7a-ef5e-4c7a-9a1e-c1a55ba10013", "Fuel Pump")
                { Gain = "fuel-pump-gain.js", GainSetup = "fuel-pump-setup.js" } },
            { EffectKind.RoadVibration, new Definition("c0a7da7a-ef5e-4c7a-9a1e-c1a55ba10014", "Road Vibration") },
            { EffectKind.Curbs, new Definition("c0a7da7a-ef5e-4c7a-9a1e-c1a55ba10015", "Curbs")
                { Gain = "curbs-gain.js", Frequency = "curbs-frequency.js" } },
            { EffectKind.GearShift, new Definition("c0a7da7a-ef5e-4c7a-9a1e-c1a55ba10016", "Gear Shift") }
        };

        private sealed class Definition
        {
            public Definition(string id, string name) { Id = new Guid(id); Name = name; }
            public Guid Id { get; }
            public string Name { get; }
            /// <summary>Template of the gain formula, null for effects without formulas.</summary>
            public string Gain { get; set; }
            /// <summary>Template of the code that SimHub runs once before the gain formula, null if there is none.</summary>
            public string GainSetup { get; set; }
            /// <summary>Template of the frequency formula, null if the frequency is fixed.</summary>
            public string Frequency { get; set; }
            /// <summary>Template of the code that SimHub runs once before the frequency formula, null if there is none.</summary>
            public string FrequencySetup { get; set; }
        }

        /// <summary>ID of the effect in every profile.</summary>
        public static Guid GetId(EffectKind kind) { return Definitions[kind].Id; }

        /// <summary>Settings of ShakeIt Bass Shakers, null if it is disabled or not loaded yet.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static ShakeItSettings GetSettings(PluginManager manager)
        {
            var plugin = manager != null ? manager.GetPlugin<ShakeITBSV3Plugin>() : null;
            return plugin != null ? plugin.Settings : null;
        }

        /// <summary>Sets the gain of the class gain groups in all profiles, so that a profile change needs no adjustment.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void ApplyClassGain(ShakeItSettings settings, double percent)
        {
            if (settings == null) { return; }
            foreach (var profile in settings.Profiles)
            {
                var group = FindGroup(profile);
                if (group != null && Math.Abs(group.Gain - percent) > 0.001) { group.Gain = percent; }
            }
        }

        /// <summary>
        /// Gives the groups of earlier versions their new name, in all profiles. A name given by the user is kept.
        /// Saves a copy of every changed profile first. Returns the number of renamed groups.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static int RenameOldGroups(ShakeItSettings settings, string backupDirectory)
        {
            var count = 0;
            foreach (var profile in settings.Profiles)
            {
                var group = FindGroup(profile);
                if (group == null || group.Description != OldGroupName) { continue; }
                SaveBackup(profile, backupDirectory);
                group.Description = GroupName;
                count++;
            }
            return count;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static ShakeItStatus GetStatus(ShakeItSettings settings)
        {
            var status = new ShakeItStatus();
            var profile = settings != null ? settings.CurrentProfile : null;
            var group = profile != null ? FindGroup(profile) : null;
            if (profile != null)
            {
                status.IsAvailable = true;
                status.ProfileName = profile.Name ?? "";
                if (group != null) { status.GroupName = group.Description ?? ""; }
            }
            foreach (EffectKind kind in Enum.GetValues(typeof(EffectKind)))
            {
                status.Effects[kind] = profile != null ? GetState(profile, group, kind) : EffectState.Unavailable;
                if (profile != null && HasSimilar(profile, kind)) { status.Similar.Add(kind); }
            }
            return status;
        }

        /// <summary>
        /// Creates the effect in the class gain group of the current profile, or updates its formulas if it exists already.
        /// Saves a copy of the profile before the first change.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static EffectSetupResult Setup(ShakeItSettings settings, EffectKind kind, double classGainPercent, string backupDirectory)
        {
            var profile = settings != null ? settings.CurrentProfile : null;
            if (profile == null) { throw new InvalidOperationException("ShakeIt Bass Shakers has no active profile."); }

            var group = FindGroup(profile);
            var state = GetState(profile, group, kind);
            if (state != EffectState.Missing && state != EffectState.Outdated) { return EffectSetupResult.Unchanged; }

            SaveBackup(profile, backupDirectory);
            if (state == EffectState.Outdated)
            {
                SetFormulas((CustomEffectContainer)FindOwn(profile, kind), Definitions[kind]);
                return EffectSetupResult.Updated;
            }
            CreateEffect(settings, profile, group ?? CreateGroup(profile, classGainPercent), kind);
            return EffectSetupResult.Created;
        }

        /// <summary>
        /// Returns an action that deletes the effect which is now in the current profile, null if there is none. It stays the same effect
        /// even if the profile changes before the user has confirmed. A copy of the profile is saved first; the group is kept.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static Action PrepareDelete(ShakeItSettings settings, EffectKind kind, string backupDirectory)
        {
            var profile = settings != null ? settings.CurrentProfile : null;
            var effect = profile != null ? FindOwn(profile, kind) : null;
            if (effect == null) { return null; }
            return () =>
            {
                // Same step as in SimHub when an effect is deleted by hand
                var parent = effect.Parent;
                if (parent == null || !parent.EffectsContainers.Contains(effect)) { return; }
                SaveBackup(profile, backupDirectory);
                parent.EffectsContainers.Remove(effect);
            };
        }

        /// <summary>The question ShakeIt asks before it deletes an effect: same dialog, same text, in the language of SimHub.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static async Task<bool> ConfirmDelete()
        {
            return await SHMessageBox.Show(SLoc.GetValue("ShakeItSettings_DeleteEffectMessage", null), SLoc.GetValue("ShakeItSettings_DeleteEffectTitle", null),
                MessageBoxButton.OKCancel, MessageBoxImage.Question) == System.Windows.Forms.DialogResult.OK;
        }

        // ---------- Finding ----------

        private static GroupContainer FindGroup(ShakeItProfile profile)
        {
            return profile.GetAllContainers(true).OfType<GroupContainer>().FirstOrDefault(x => x.ContainerId == GroupId);
        }

        private static EffectsContainerBase FindOwn(ShakeItProfile profile, EffectKind kind)
        {
            var id = Definitions[kind].Id;
            return profile.GetAllContainers().FirstOrDefault(x => x.ContainerId == id);
        }

        private static EffectState GetState(ShakeItProfile profile, GroupContainer group, EffectKind kind)
        {
            var effect = FindOwn(profile, kind);
            if (effect == null) { return EffectState.Missing; }
            var custom = effect as CustomEffectContainer;
            if (custom != null && !HasCurrentFormulas(custom, Definitions[kind])) { return EffectState.Outdated; }
            if (!effect.GetEffectiveIsEnabled()) { return EffectState.Off; }
            return group != null && ParentGroups(effect).Any(g => ReferenceEquals(g, group)) ? EffectState.Ready : EffectState.Outside;
        }

        /// <summary>Is another effect active that would probably vibrate at the same time as the one of the plugin?</summary>
        private static bool HasSimilar(ShakeItProfile profile, EffectKind kind)
        {
            return profile.GetAllContainers()
                .Any(x => Definitions.Values.All(d => d.Id != x.ContainerId) && IsSimilar(x, kind) && x.GetEffectiveIsEnabled());
        }

        private static bool IsSimilar(EffectsContainerBase container, EffectKind kind)
        {
            switch (kind)
            {
                case EffectKind.RoadVibration: return container is WheelsVibrationContainer;
                case EffectKind.GearShift: return container is GearEffectContainer;
                default:
                    // Custom effects can do anything, so only the name and the formula header are clues.
                    var custom = container as CustomEffectContainer;
                    if (custom == null) { return false; }
                    return string.Equals((custom.Description ?? "").Trim(), Definitions[kind].Name, StringComparison.OrdinalIgnoreCase)
                        || kind == EffectKind.EngineVibration && custom.FrontLeftFormula != null && FormulaGenerator.IsOwnFormula(custom.FrontLeftFormula.Expression);
            }
        }

        private static IEnumerable<GroupContainer> ParentGroups(EffectsContainerBase container)
        {
            for (var g = container.Parent as GroupContainer; g != null; g = g.Parent as GroupContainer) { yield return g; }
        }

        private static bool HasCurrentFormulas(CustomEffectContainer effect, Definition definition)
        {
            return effect.ForceFrequencies == (definition.Frequency != null)
                && IsCurrent(effect.FrontLeftFormula, definition.Gain, definition.GainSetup)
                && (definition.Frequency == null || IsCurrent(effect.FrontLeftFrequencyFormula, definition.Frequency, definition.FrequencySetup));
        }

        private static bool IsCurrent(ExpressionValue formula, string template, string setupTemplate)
        {
            return formula != null && formula.UseJavascript
                && FormulaGenerator.IsSameFormula(formula.Expression, FormulaGenerator.Build(template))
                && FormulaGenerator.IsSameFormula(formula.PreExpression, setupTemplate != null ? FormulaGenerator.Build(setupTemplate) : "");
        }

        // ---------- Changing ----------

        /// <summary>Creates the group at the top level, so that it is in the same place in every profile.</summary>
        private static GroupContainer CreateGroup(ShakeItProfile profile, double classGainPercent)
        {
            var group = new GroupContainer
            {
                ContainerId = GroupId,
                Description = GroupName,
                IsEnabled = true,
                EditorExpanded = true,
                Gain = classGainPercent
            };
            group.SetDefaults(profile.OutputMode);
            profile.EffectsContainers.Insert(0, group);
            return group;
        }

        private static void CreateEffect(ShakeItSettings settings, ShakeItProfile profile, GroupContainer group, EffectKind kind)
        {
            var definition = Definitions[kind];
            EffectsContainerBase effect;
            switch (kind)
            {
                case EffectKind.RoadVibration: effect = new WheelsVibrationContainer { AggregationMode = LeftRight }; break;
                case EffectKind.GearShift: effect = new GearEffectContainer(); break;
                default:
                    var custom = new CustomEffectContainer { AggregationMode = Mono };
                    SetFormulas(custom, definition);
                    effect = custom;
                    break;
            }
            effect.ContainerId = definition.Id;
            effect.Description = definition.Name;
            // Same steps as in SimHub when an effect is added by hand
            effect.IsEnabled = true;
            effect.SetDefaults(profile.OutputMode);
            effect.LoadDefaultSettings();
            effect.LoadDefaultPlatformSettings(profile, settings);
            ApplyStartValues(effect, kind);
            group.EffectsContainers.Add(effect);
        }

        /// <summary>Tuned start values; the user can change all of them in ShakeIt afterwards.</summary>
        private static void ApplyStartValues(EffectsContainerBase effect, EffectKind kind)
        {
            var tone = effect.Output as ToneOutput;
            var gamma = effect.Filter as GammaFilter;
            switch (kind)
            {
                case EffectKind.EngineVibration:
                    effect.Gain = 60;
                    SetChannelGroup(effect, "Engine Vibration");
                    break;
                case EffectKind.EngineStart:
                    effect.Gain = 12.3;
                    SetChannelGroup(effect, "Engine Start FX");
                    if (tone != null) { tone.Delay = 200; }
                    if (gamma != null) { gamma.GammaValue = 2.35; gamma.InputGain = 98; }
                    break;
                case EffectKind.FuelPump:
                    effect.Gain = 5.8;
                    SetChannelGroup(effect, "Fuel Pump FX");
                    if (tone != null) { SetFrequency(tone, 100, null); }
                    break;
                case EffectKind.RoadVibration:
                    effect.Gain = 25;
                    if (tone != null) { SetFrequency(tone, 28, 68); }
                    if (gamma != null) { gamma.GammaValue = 1; gamma.InputGain = 100; gamma.MinimumForce = 25; gamma.Threshold = 1; }
                    var road = (WheelsVibrationContainer)effect;
                    road.AutocalibrationMax = 100;
                    road.UseAutoThreshold = true;
                    road.AutoThresholdValue = 5;
                    break;
                case EffectKind.Curbs:
                    effect.Gain = 100;
                    SetChannelGroup(effect, "LFX - Curbs");
                    break;
                case EffectKind.GearShift:
                    effect.Gain = 84.7;
                    var gear = (GearEffectContainer)effect;
                    gear.GearMode = (GearMode)1;
                    gear.ModulateGainUsingRpms = true;
                    gear.MinFeedbackRpmPercent = 5;
                    gear.MaxFeedbackRpmPercent = 50;
                    gear.AlwaysIgnoreNeutral = false;
                    gear.IgnoreNeutral = true;
                    gear.NeutralDebouningTime = 200;
                    gear.EngagingDebouningTime = 100;
                    var pulse = effect.Filter as PulseFilter;
                    if (pulse != null) { pulse.Duration = 86; }
                    var single = effect.Output as SingleToneOutput;
                    if (single != null) { single.Frequency = 48; single.UsePrehemptiveMode = true; }
                    break;
            }
        }

        private static void SetFrequency(ToneOutput output, int frequency, int? highFrequency)
        {
            output.Frequency = frequency;
            output.UseHighFrequency = highFrequency.HasValue;
            if (highFrequency.HasValue) { output.HighFrequency = highFrequency.Value; }
            output.UseWhiteNoise = false;
        }

        /// <summary>Effects with the same channel group share their output assignment in ShakeIt.</summary>
        private static void SetChannelGroup(EffectsContainerBase effect, string name)
        {
            if (effect.Output == null) { return; }
            effect.Output.AssignToChannelGroup = true;
            effect.Output.ChannelGroupName = name;
        }

        private static void SetFormulas(CustomEffectContainer effect, Definition definition)
        {
            effect.FrontLeftFormula = CreateFormula(definition.Gain, definition.GainSetup);
            if (definition.Frequency != null) { effect.FrontLeftFrequencyFormula = CreateFormula(definition.Frequency, definition.FrequencySetup); }
            effect.ForceFrequencies = definition.Frequency != null;
        }

        private static ExpressionValue CreateFormula(string template, string setupTemplate)
        {
            var formula = new ExpressionValue(FormulaGenerator.Build(template), Interpreter.Javascript) { JsExtensions = JsExtensionsLoading.None };
            if (setupTemplate != null) { formula.PreExpression = FormulaGenerator.Build(setupTemplate); }
            return formula;
        }

        /// <summary>Saves the profile in the format of SimHub, so that it can be imported in ShakeIt.</summary>
        private static void SaveBackup(ShakeItProfile profile, string directory)
        {
            Directory.CreateDirectory(directory);
            var name = SimulationNames.FileName(profile.Name ?? "") + " " + DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss-fff", CultureInfo.InvariantCulture);
            var file = Path.Combine(directory, name.Trim() + ".siprofile");
            // never overwrite an earlier copy
            for (var i = 2; File.Exists(file); i++) { file = Path.Combine(directory, name.Trim() + " (" + i + ").siprofile"); }
            profile.ToJsonFile(file);
        }
    }
}

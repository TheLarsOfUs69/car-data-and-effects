using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows;
using Newtonsoft.Json;
using SimHub.Plugins;
using SimHub.Plugins.DataPlugins.ShakeItV3;
using SimHub.Plugins.DataPlugins.ShakeItV3.EffectsContainers;
using SimHub.Plugins.DataPlugins.ShakeItV3.Filters;
using SimHub.Plugins.DataPlugins.ShakeItV3.Outputs.Audio;
using SimHub.Plugins.DataPlugins.ShakeItV3.Settings;
using SimHub.Plugins.DataPlugins.ShakeItV3.Settings.Audio;
using SimHub.Plugins.OutputPlugins.Dash.GLCDTemplating;
using SimHub.Plugins.Styles;
using WoteverCommon;
using WoteverLocalization;

namespace User.CarDataPlugin
{
    /// <summary>Effects the plugin can set up in ShakeIt.</summary>
    public enum EffectKind { EngineVibration, EngineStart, FuelPump, RoadVibration, CurbRumble, GearShift }

    public enum EffectState
    {
        /// <summary>ShakeIt or its profile is not available.</summary>
        Unavailable,
        Missing,
        /// <summary>Set up, but moved out of its own group in ShakeIt.</summary>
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
        /// <summary>Name of the main group in the current profile, null if there is none yet.</summary>
        public string GroupName { get; set; }
        public Dictionary<EffectKind, EffectState> Effects { get; } = new Dictionary<EffectKind, EffectState>();
        /// <summary>Kinds for which the profile contains another active effect that is not from the plugin.</summary>
        public HashSet<EffectKind> Similar { get; } = new HashSet<EffectKind>();
    }

    /// <summary>
    /// Sets up the effects of the plugin in ShakeIt Bass Shakers and controls their gain.
    /// All effects are in one main group, each of them in a group of its own. SimHub multiplies the gain of an effect by the gains of
    /// all groups around it, so the own group applies the class gain or its override; the gain of the main group belongs to the user.
    /// The plugin only creates, updates and deletes its own effects and groups, which it recognizes by
    /// fixed IDs; all other effects in the profile are never changed. SimHub does not document these classes: after an update of SimHub they may
    /// have changed, so callers must expect exceptions. All methods must be called on the UI thread.
    /// </summary>
    public static class ShakeItEffects
    {
        /// <summary>Identifies the main group in every profile, also after renaming, moving or copying the profile.</summary>
        public static readonly Guid GroupId = new Guid("c0a7da7a-ef5e-4c7a-9a1e-c1a55ba10001");

        public const string GroupName = "Car Data & Effects";

        /// <summary>Name of the group up to version 0.7.4.</summary>
        private const string OldGroupName = "Car Data & Effects – Class Gain";

        private const string Mono = "Mono";
        private const string LeftRight = "Left/Right";

        /// <summary>IDs and names of the effects. Never change an ID, otherwise existing effects are no longer recognized.</summary>
        private static readonly Dictionary<EffectKind, Definition> Definitions = new Dictionary<EffectKind, Definition>
        {
            { EffectKind.EngineVibration, new Definition("c0a7da7a-ef5e-4c7a-9a1e-c1a55ba10011", "c0a7da7a-ef5e-4c7a-9a1e-c1a55ba10021", "Engine Vibration")
                { ChannelGroup = "CDFX - Engine Vibration", Gain = FormulaGenerator.GainResourceName, Frequency = FormulaGenerator.FrequencyResourceName } },
            { EffectKind.EngineStart, new Definition("c0a7da7a-ef5e-4c7a-9a1e-c1a55ba10012", "c0a7da7a-ef5e-4c7a-9a1e-c1a55ba10022", "Engine Start")
                { ChannelGroup = "CDFX - Engine Start", Gain = "engine-start-gain.js", Frequency = "engine-start-frequency.js", FrequencySetup = "engine-start-setup.js" } },
            { EffectKind.FuelPump, new Definition("c0a7da7a-ef5e-4c7a-9a1e-c1a55ba10013", "c0a7da7a-ef5e-4c7a-9a1e-c1a55ba10023", "Fuel Pump")
                { ChannelGroup = "CDFX - Fuel Pump", Gain = "fuel-pump-gain.js", GainSetup = "fuel-pump-setup.js" } },
            { EffectKind.RoadVibration, new Definition("c0a7da7a-ef5e-4c7a-9a1e-c1a55ba10014", "c0a7da7a-ef5e-4c7a-9a1e-c1a55ba10024", "Road Vibration")
                { ChannelGroup = "CDFX - Road Vibration" } },
            { EffectKind.CurbRumble, new Definition("c0a7da7a-ef5e-4c7a-9a1e-c1a55ba10015", "c0a7da7a-ef5e-4c7a-9a1e-c1a55ba10025", "Curb Rumble")
                { Gain = "curb-rumble-gain.js", Frequency = "curb-rumble-frequency.js", ChannelGroup = "CDFX - Curb Rumble", OldName = "Curbs", OldChannelGroup = "LFX - Curbs" } },
            { EffectKind.GearShift, new Definition("c0a7da7a-ef5e-4c7a-9a1e-c1a55ba10016", "c0a7da7a-ef5e-4c7a-9a1e-c1a55ba10026", "Gear Shift")
                { ChannelGroup = "CDFX - Gear Shift" } }
        };

        private sealed class Definition
        {
            public Definition(string id, string groupId, string name) { Id = new Guid(id); GroupId = new Guid(groupId); Name = name; }
            public Guid Id { get; }
            /// <summary>ID of the group that contains only this effect and applies its class gain.</summary>
            public Guid GroupId { get; }
            public string Name { get; }
            /// <summary>Template of the gain formula, null for effects without formulas.</summary>
            public string Gain { get; set; }
            /// <summary>Template of the code that SimHub runs once before the gain formula, null if there is none.</summary>
            public string GainSetup { get; set; }
            /// <summary>Template of the frequency formula, null if the frequency is fixed.</summary>
            public string Frequency { get; set; }
            /// <summary>Template of the code that SimHub runs once before the frequency formula, null if there is none.</summary>
            public string FrequencySetup { get; set; }
            /// <summary>Channel group of the output for new effects; the user can change it in ShakeIt.</summary>
            public string ChannelGroup { get; set; }
            /// <summary>Name in earlier versions, null if it has never changed.</summary>
            public string OldName { get; set; }
            /// <summary>Channel group in earlier versions, null if it has never changed.</summary>
            public string OldChannelGroup { get; set; }
        }

        /// <summary>ID of the effect in every profile.</summary>
        public static Guid GetId(EffectKind kind) { return Definitions[kind].Id; }

        /// <summary>ID of the group around the effect in every profile.</summary>
        public static Guid GetGroupId(EffectKind kind) { return Definitions[kind].GroupId; }

        /// <summary>Settings of ShakeIt Bass Shakers, null if it is disabled or not loaded yet.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static ShakeItSettings GetSettings(PluginManager manager)
        {
            var plugin = manager != null ? manager.GetPlugin<ShakeITBSV3Plugin>() : null;
            return plugin != null ? plugin.Settings : null;
        }

        /// <summary>
        /// Sets the gain in percent of the groups around the effects in all profiles, so that a profile change needs no adjustment.
        /// The gain of the main group is not changed.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void ApplyGains(ShakeItSettings settings, Func<EffectKind, double> gainOf)
        {
            if (settings == null) { return; }
            foreach (var profile in settings.Profiles)
            {
                foreach (var group in profile.GetAllContainers(true).OfType<GroupContainer>())
                {
                    foreach (var definition in Definitions.Where(x => x.Value.GroupId == group.ContainerId))
                    {
                        var percent = gainOf(definition.Key);
                        if (Math.Abs(group.Gain - percent) > 0.001) { group.Gain = percent; }
                    }
                }
            }
        }

        /// <summary>IDs of the profiles whose main group is switched off.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static List<string> GetProfilesWithGroupOff(ShakeItSettings settings)
        {
            return settings.Profiles.Where(x => { var group = FindGroup(x); return group != null && !group.IsEnabled; }).Select(x => x.ProfileId.ToString()).ToList();
        }

        /// <summary>Switches the main groups of all profiles on or off, except those of the given profiles.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void SwitchGroups(ShakeItSettings settings, bool enabled, ICollection<string> except)
        {
            foreach (var profile in settings.Profiles)
            {
                var group = FindGroup(profile);
                if (group != null && group.IsEnabled != enabled && !except.Contains(profile.ProfileId.ToString())) { group.IsEnabled = enabled; }
            }
        }

        /// <summary>
        /// Converts the profile of an earlier version: old names (a name given by the user is kept), effects without a group
        /// of their own. Saves a copy of the profile before a change. Returns whether something has changed.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static bool UpgradeProfile(ShakeItSettings settings, ShakeItProfile profile, Func<EffectKind, double> gainOf, string backupDirectory)
        {
            var group = FindGroup(profile);
            var rename = group != null && group.Description == OldGroupName;
            var convert = group != null && !HasEffectGroups(profile) && Definitions.Keys.Any(x => IsInside(FindOwn(profile, x), group));
            var renamed = Definitions.Where(x => HasOldNames(profile, x.Key)).ToList();
            if (!rename && !convert && renamed.Count == 0) { return false; }
            SaveBackup(profile, backupDirectory);
            if (rename) { group.Description = GroupName; }
            if (convert) { ConvertOldGroup(profile, group, gainOf); }
            foreach (var x in renamed) { ReplaceOldNames(settings, profile, x.Key); }
            return true;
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
                status.Effects[kind] = profile != null ? GetState(profile, kind) : EffectState.Unavailable;
                if (profile != null && HasSimilar(profile, kind)) { status.Similar.Add(kind); }
            }
            return status;
        }

        /// <summary>
        /// Creates the effect with its group in the current profile, or updates its formulas if it exists already.
        /// Saves a copy of the profile before the first change.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static EffectSetupResult Setup(ShakeItSettings settings, EffectKind kind, Func<EffectKind, double> gainOf, string backupDirectory)
        {
            var profile = settings != null ? settings.CurrentProfile : null;
            if (profile == null) { throw new InvalidOperationException("ShakeIt Bass Shakers has no active profile."); }

            var state = GetState(profile, kind);
            if (state != EffectState.Missing && state != EffectState.Outdated) { return EffectSetupResult.Unchanged; }

            SaveBackup(profile, backupDirectory);
            if (state == EffectState.Outdated)
            {
                SetFormulas((CustomEffectContainer)FindOwn(profile, kind), Definitions[kind]);
                return EffectSetupResult.Updated;
            }
            var group = FindGroup(profile);
            if (group == null)
            {
                // At the top level, so that it is in the same place in every profile
                group = CreateGroup(profile, GroupId, GroupName, 100);
                profile.EffectsContainers.Insert(0, group);
            }
            else if (!HasEffectGroups(profile)) { ConvertOldGroup(profile, group, gainOf); }
            var effectGroup = FindGroup(profile, Definitions[kind].GroupId);
            if (effectGroup == null)
            {
                effectGroup = CreateGroup(profile, Definitions[kind].GroupId, Definitions[kind].Name, gainOf(kind));
                group.EffectsContainers.Add(effectGroup);
            }
            CreateEffect(settings, profile, effectGroup, kind);
            return EffectSetupResult.Created;
        }

        /// <summary>
        /// Returns an action that deletes the effect which is now in the current profile, null if there is none. It stays the same effect
        /// even if the profile changes before the user has confirmed. A copy of the profile is saved first.
        /// The group of the effect is deleted as well unless it contains something else; the main group is kept.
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
                var group = FindGroup(profile, Definitions[kind].GroupId);
                if (group != null && group.EffectsContainers.Count == 0 && group.Parent != null) { group.Parent.EffectsContainers.Remove(group); }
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

        private static GroupContainer FindGroup(ShakeItProfile profile) { return FindGroup(profile, GroupId); }

        private static GroupContainer FindGroup(ShakeItProfile profile, Guid id)
        {
            return profile.GetAllContainers(true).OfType<GroupContainer>().FirstOrDefault(x => x.ContainerId == id);
        }

        /// <summary>Up to version 0.7.5 the effects were directly in the main group.</summary>
        private static bool HasEffectGroups(ShakeItProfile profile)
        {
            return Definitions.Values.Any(x => FindGroup(profile, x.GroupId) != null);
        }

        private static bool IsInside(EffectsContainerBase effect, GroupContainer group)
        {
            return effect != null && ParentGroups(effect).Any(x => ReferenceEquals(x, group));
        }

        private static EffectsContainerBase FindOwn(ShakeItProfile profile, EffectKind kind)
        {
            var id = Definitions[kind].Id;
            return profile.GetAllContainers().FirstOrDefault(x => x.ContainerId == id);
        }

        private static EffectState GetState(ShakeItProfile profile, EffectKind kind)
        {
            var effect = FindOwn(profile, kind);
            if (effect == null) { return EffectState.Missing; }
            var custom = effect as CustomEffectContainer;
            if (custom != null && !HasCurrentFormulas(custom, Definitions[kind])) { return EffectState.Outdated; }
            if (!effect.GetEffectiveIsEnabled()) { return EffectState.Off; }
            return ParentGroups(effect).Any(x => x.ContainerId == Definitions[kind].GroupId) ? EffectState.Ready : EffectState.Outside;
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
                    var name = (custom.Description ?? "").Trim();
                    return string.Equals(name, Definitions[kind].Name, StringComparison.OrdinalIgnoreCase)
                        || Definitions[kind].OldName != null && string.Equals(name, Definitions[kind].OldName, StringComparison.OrdinalIgnoreCase)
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

        private static GroupContainer CreateGroup(ShakeItProfile profile, Guid id, string name, double gain)
        {
            var group = new GroupContainer
            {
                ContainerId = id,
                Description = name,
                IsEnabled = true,
                EditorExpanded = true,
                Gain = gain
            };
            group.SetDefaults(profile.OutputMode);
            return group;
        }

        /// <summary>
        /// Puts every effect of the plugin inside the main group into a group of its own, in the same place. These groups take over the
        /// class gain from the main group, which is set to 100% last, so that nothing becomes louder in between.
        /// </summary>
        private static void ConvertOldGroup(ShakeItProfile profile, GroupContainer group, Func<EffectKind, double> gainOf)
        {
            foreach (var definition in Definitions)
            {
                var effect = FindOwn(profile, definition.Key);
                if (!IsInside(effect, group)) { continue; }
                var effectGroup = CreateGroup(profile, definition.Value.GroupId, definition.Value.Name, gainOf(definition.Key));
                var siblings = effect.Parent.EffectsContainers;
                var index = siblings.IndexOf(effect);
                siblings.Remove(effect);
                effectGroup.EffectsContainers.Add(effect);
                siblings.Insert(index, effectGroup);
            }
            group.Gain = 100;
        }

        /// <summary>Do the effect, its group or its output still have the names of an earlier version?</summary>
        private static bool HasOldNames(ShakeItProfile profile, EffectKind kind)
        {
            var definition = Definitions[kind];
            if (definition.OldName == null) { return false; }
            var effect = FindOwn(profile, kind);
            var group = FindGroup(profile, definition.GroupId);
            return effect != null && (effect.Description == definition.OldName || HasOldChannelGroup(effect, definition))
                || group != null && group.Description == definition.OldName;
        }

        private static bool HasOldChannelGroup(EffectsContainerBase effect, Definition definition)
        {
            return definition.OldChannelGroup != null && effect.Output != null && effect.Output.ChannelGroupName == definition.OldChannelGroup;
        }

        private static void ReplaceOldNames(ShakeItSettings settings, ShakeItProfile profile, EffectKind kind)
        {
            var definition = Definitions[kind];
            var group = FindGroup(profile, definition.GroupId);
            if (group != null && group.Description == definition.OldName) { group.Description = definition.Name; }
            var effect = FindOwn(profile, kind);
            if (effect == null) { return; }
            if (effect.Description == definition.OldName) { effect.Description = definition.Name; }
            if (!HasOldChannelGroup(effect, definition)) { return; }
            // First the outputs, as SimHub reads them as soon as the name changes
            CopyChannels(settings.OutputManager, effect.ContainerType + definition.OldChannelGroup, effect.ContainerType + definition.ChannelGroup);
            CopyChannels(profile.OutputManager, effect.ContainerType + definition.OldChannelGroup, effect.ContainerType + definition.ChannelGroup);
            effect.Output.ChannelGroupName = definition.ChannelGroup;
        }

        /// <summary>
        /// Copies the outputs of a channel group on all sound cards. The old entry is kept, as effects of the user may have the same channel
        /// group, and an existing entry of the new group is not overwritten.
        /// </summary>
        private static void CopyChannels(IOutputManager manager, string from, string to)
        {
            var sound = manager as SoundOutputManager;
            if (sound == null || sound.ChannelsSettingsV3 == null) { return; }
            foreach (var card in sound.ChannelsSettingsV3)
            {
                var store = card.EffectToChannelsMapStore;
                if (store == null || !store.ContainsKey(from) || store.ContainsKey(to)) { continue; }
                // A real copy through the format of the settings file, so that both can be changed independently
                var copy = JsonConvert.SerializeObject(store[from]);
                store[to] = (Dictionary<GameReaderCommon.Enums.FFBPlacement, SimHub.Plugins.DataPlugins.ShakeItV3.Settings.Common.EffectToChannelsMap>)JsonConvert.DeserializeObject(copy, store[from].GetType());
            }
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
            // SimHub has a default assignment of the outputs for its own effects: a new channel group starts with a copy of it
            if (!(effect is CustomEffectContainer))
            {
                CopyChannels(settings.OutputManager, effect.ContainerType, effect.ContainerType + definition.ChannelGroup);
                CopyChannels(profile.OutputManager, effect.ContainerType, effect.ContainerType + definition.ChannelGroup);
            }
            ApplyStartValues(effect, kind);
            group.EffectsContainers.Add(effect);
        }

        /// <summary>Tuned start values; the user can change all of them in ShakeIt afterwards.</summary>
        private static void ApplyStartValues(EffectsContainerBase effect, EffectKind kind)
        {
            var tone = effect.Output as ToneOutput;
            var gamma = effect.Filter as GammaFilter;
            SetChannelGroup(effect, Definitions[kind].ChannelGroup);
            switch (kind)
            {
                case EffectKind.EngineVibration:
                    effect.Gain = 60;
                    break;
                case EffectKind.EngineStart:
                    effect.Gain = 12.3;
                    if (tone != null) { tone.Delay = 200; }
                    if (gamma != null) { gamma.GammaValue = 2.35; gamma.InputGain = 98; }
                    break;
                case EffectKind.FuelPump:
                    effect.Gain = 5.8;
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
                case EffectKind.CurbRumble:
                    effect.Gain = 100;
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

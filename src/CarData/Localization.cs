using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows.Data;
using System.Windows.Markup;
using System.Xml.Linq;

namespace User.CarDataPlugin
{
    /// <summary>
    /// Languages of the plugin. The texts are stored as SimHub-compliant .resx files in the
    /// "Languages" folder of the SimHub installation:
    ///   User.CarData.resx          = default language (English, culture "en")
    ///   User.CarData.de-DE.resx    = German
    ///   User.CarData.&lt;code&gt;.resx = further languages
    /// Missing files are created from the templates embedded in the plugin; existing files are
    /// never overwritten automatically. The language always follows the one set in SimHub;
    /// if it is not available or a single text is missing or empty, the English text applies.
    /// </summary>
    public static class Loc
    {
        private const string DefaultLanguageCode = "en";
        private const string FileBaseName = "User.CarData";
        private const string EmbeddedPrefix = "lang.";
        private const string EmbeddedSuffix = ".resx";

        /// <summary>Immutable state of the active language; a change replaces the whole object.</summary>
        private sealed class ActiveLanguage
        {
            public string Code = "";
            public string SimHubCode = "";
            public Dictionary<string, string> Texts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        private static readonly object Sync = new object();
        private static readonly Dictionary<string, Dictionary<string, string>> External =
            new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, Dictionary<string, string>> Embedded =
            new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        private static readonly Lazy<Dictionary<string, string>> CultureNames = new Lazy<Dictionary<string, string>>(BuildCultureNames);
        private static readonly Regex PlaceholderRegex = new Regex(@"\{([A-Za-z0-9_]+)\}", RegexOptions.Compiled);

        private static volatile ActiveLanguage _current;

        /// <summary>The active language has changed (bound XAML texts are already updated at this point).</summary>
        public static event EventHandler LanguageChanged;

        public static string CurrentLanguageCode { get { return Current.Code; } }

        public static string SimHubLanguageCode { get { return Current.SimHubCode; } }

        private static ActiveLanguage Current
        {
            get
            {
                if (_current == null) { Initialize(null); }
                return _current;
            }
        }

        /// <summary>Sets the language folder (default: "Languages" next to the program) and loads the files.</summary>
        public static void Initialize(string languageDirectory)
        {
            lock (Sync)
            {
                var directory = string.IsNullOrWhiteSpace(languageDirectory)
                    ? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Languages")
                    : languageDirectory;
                LoadEmbeddedLocked();
                ExtractMissingTemplatesLocked(directory);
                LoadExternalLocked(directory);
            }
            Activate(GetSimHubLanguageCode());
        }

        /// <summary>Picks up a language change in SimHub; the plugin calls this regularly.</summary>
        public static void RefreshLanguage()
        {
            var code = GetSimHubLanguageCode();
            if (!string.Equals(Current.SimHubCode, code, StringComparison.OrdinalIgnoreCase)) { Activate(code); }
        }

        /// <summary>Activates the texts for the given SimHub language and reports the change.</summary>
        internal static void Activate(string simHubCode)
        {
            lock (Sync)
            {
                var code = ResolveLanguageLocked(simHubCode);
                var texts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                // The embedded template only replaces a file that is missing or invalid as a whole;
                // single missing texts always come from English.
                AddMissingTexts(texts, External.ContainsKey(code) ? External : Embedded, code);
                AddMissingTexts(texts, External, DefaultLanguageCode);
                AddMissingTexts(texts, Embedded, DefaultLanguageCode);
                _current = new ActiveLanguage { Code = code, SimHubCode = simHubCode ?? "", Texts = texts };
            }

            TranslationManager.Instance.RaiseAll();
            var handler = LanguageChanged;
            if (handler != null) { handler(null, EventArgs.Empty); }
        }

        /// <summary>Text for the key; the key itself if there is no entry.</summary>
        public static string T(string key)
        {
            if (string.IsNullOrEmpty(key)) { return ""; }
            string value;
            return Current.Texts.TryGetValue(key, out value) ? value : key;
        }

        /// <summary>
        /// Returns the text for the key and replaces named placeholders.
        /// Usage: F("Key", "name", value, "count", number).
        /// </summary>
        public static string F(string key, params object[] nameValuePairs)
        {
            var text = T(key);
            if (nameValuePairs == null || nameValuePairs.Length < 2) { return text; }
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            for (var i = 0; i + 1 < nameValuePairs.Length; i += 2)
            {
                var name = Convert.ToString(nameValuePairs[i], CultureInfo.InvariantCulture);
                if (string.IsNullOrEmpty(name)) { continue; }
                values[name] = Convert.ToString(nameValuePairs[i + 1], CultureInfo.CurrentCulture) ?? "";
            }
            return PlaceholderRegex.Replace(text, delegate(Match m)
            {
                string replacement;
                return values.TryGetValue(m.Groups[1].Value, out replacement) ? replacement : m.Value;
            });
        }

        /// <summary>Whether the text is the entry for the key in any available language, including the embedded templates.</summary>
        internal static bool IsTextInAnyLanguage(string key, string text)
        {
            lock (Sync)
            {
                return External.Values.Concat(Embedded.Values).Any(texts =>
                {
                    string value;
                    return texts.TryGetValue(key, out value) && string.Equals(value, text, StringComparison.Ordinal);
                });
            }
        }

        // ---------- Resolution ----------

        /// <summary>Best available language: exact, then same base language (de -> de-DE), then English.</summary>
        private static string ResolveLanguageLocked(string simHubCode)
        {
            var available = External.Keys.Concat(Embedded.Keys)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(c => c, StringComparer.OrdinalIgnoreCase)
                .ToList();
            // Without SimHub (e.g. in tests), the default language applies.
            var preferred = string.IsNullOrWhiteSpace(simHubCode) ? DefaultLanguageCode : simHubCode.Trim();
            var neutral = preferred.Split('-')[0];
            return available.FirstOrDefault(c => string.Equals(c, preferred, StringComparison.OrdinalIgnoreCase))
                ?? available.FirstOrDefault(c => string.Equals(c.Split('-')[0], neutral, StringComparison.OrdinalIgnoreCase))
                ?? DefaultLanguageCode;
        }

        private static void AddMissingTexts(Dictionary<string, string> target, Dictionary<string, Dictionary<string, string>> languages, string code)
        {
            Dictionary<string, string> source;
            if (!languages.TryGetValue(code, out source)) { return; }
            foreach (var pair in source)
            {
                if (!target.ContainsKey(pair.Key)) { target[pair.Key] = pair.Value; }
            }
        }

        // ---------- Loading the .resx files ----------

        /// <summary>Embedded templates as pairs of culture code and resource name.</summary>
        private static IEnumerable<KeyValuePair<string, string>> EmbeddedTemplates()
        {
            foreach (var name in typeof(Loc).Assembly.GetManifestResourceNames())
            {
                if (!name.StartsWith(EmbeddedPrefix, StringComparison.OrdinalIgnoreCase)
                    || !name.EndsWith(EmbeddedSuffix, StringComparison.OrdinalIgnoreCase)) { continue; }
                var code = CanonicalCultureName(name.Substring(EmbeddedPrefix.Length, name.Length - EmbeddedPrefix.Length - EmbeddedSuffix.Length));
                if (code != null) { yield return new KeyValuePair<string, string>(code, name); }
            }
        }

        private static void LoadEmbeddedLocked()
        {
            if (Embedded.Count > 0) { return; }
            foreach (var template in EmbeddedTemplates())
            {
                using (var stream = typeof(Loc).Assembly.GetManifestResourceStream(template.Value))
                {
                    Embedded[template.Key] = ParseResx(XDocument.Load(stream, LoadOptions.PreserveWhitespace));
                }
            }
        }

        private static void ExtractMissingTemplatesLocked(string directory)
        {
            try
            {
                foreach (var template in EmbeddedTemplates())
                {
                    var path = Path.Combine(directory, FileNameForCode(template.Key));
                    if (File.Exists(path)) { continue; }
                    Directory.CreateDirectory(directory);
                    using (var stream = typeof(Loc).Assembly.GetManifestResourceStream(template.Value))
                    using (var file = File.Create(path))
                    {
                        stream.CopyTo(file);
                    }
                }
            }
            catch
            {
                // No write access or similar: the embedded texts still work.
            }
        }

        private static void LoadExternalLocked(string directory)
        {
            External.Clear();
            if (!Directory.Exists(directory)) { return; }
            foreach (var file in Directory.GetFiles(directory, FileBaseName + "*.resx"))
            {
                var code = CodeFromFileName(Path.GetFileName(file));
                if (code == null) { continue; }
                try { External[code] = ParseResx(XDocument.Load(file, LoadOptions.PreserveWhitespace)); }
                catch (Exception ex)
                {
                    CarData.LogWarn("Language file " + Path.GetFileName(file) + " is invalid, using the built-in texts: " + ex.Message);
                }
            }
        }

        private static string CodeFromFileName(string fileName)
        {
            var name = Path.GetFileNameWithoutExtension(fileName);
            if (string.Equals(name, FileBaseName, StringComparison.OrdinalIgnoreCase)) { return DefaultLanguageCode; }
            var prefix = FileBaseName + ".";
            if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) { return null; }
            var suffix = name.Substring(prefix.Length);
            // SimHub treats the base file as English; a file named "....en.resx" is invalid.
            if (string.Equals(suffix, DefaultLanguageCode, StringComparison.OrdinalIgnoreCase)) { return null; }
            return CanonicalCultureName(suffix);
        }

        private static string FileNameForCode(string code)
        {
            if (string.Equals(code, DefaultLanguageCode, StringComparison.OrdinalIgnoreCase)) { return FileBaseName + ".resx"; }
            return FileBaseName + "." + code + ".resx";
        }

        private static string CanonicalCultureName(string code)
        {
            string name;
            return CultureNames.Value.TryGetValue(code.Trim(), out name) ? name : null;
        }

        private static Dictionary<string, string> BuildCultureNames()
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var culture in CultureInfo.GetCultures(CultureTypes.AllCultures))
            {
                if (!string.IsNullOrEmpty(culture.Name)) { map[culture.Name] = culture.Name; }
            }
            return map;
        }

        private static Dictionary<string, string> ParseResx(XDocument doc)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var data in doc.Root.Elements("data"))
            {
                var name = (string)data.Attribute("name");
                if (string.IsNullOrWhiteSpace(name)) { continue; }
                // Plain strings only; typed resources (images, icons) are ignored.
                if (data.Attribute("type") != null || data.Attribute("mimetype") != null) { continue; }
                var valueElement = data.Element("value");
                // Empty texts count as missing.
                if (valueElement == null || string.IsNullOrWhiteSpace(valueElement.Value)) { continue; }
                result[name.Trim()] = valueElement.Value;
            }
            return result;
        }

        // ---------- SimHub language ----------

        /// <summary>Culture code of the language set in SimHub; empty if it cannot be determined.</summary>
        private static string GetSimHubLanguageCode()
        {
            try
            {
                var assembly = AppDomain.CurrentDomain.GetAssemblies()
                    .FirstOrDefault(a => string.Equals(a.GetName().Name, "WoteverLocalization", StringComparison.OrdinalIgnoreCase))
                    ?? Assembly.Load("WoteverLocalization");
                var providerType = assembly.GetType("WoteverLocalization.LocalizationProvider", true);
                var provider = providerType.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static).GetValue(null, null);
                var language = providerType.GetProperty("CurrentLanguage", BindingFlags.Public | BindingFlags.Instance).GetValue(provider, null);
                return (language.GetType().GetProperty("Code", BindingFlags.Public | BindingFlags.Instance).GetValue(language, null) as string) ?? "";
            }
            catch
            {
                return "";
            }
        }
    }

    /// <summary>
    /// Binding source for XAML: {loc:Loc Key} binds to the indexer and updates
    /// automatically as soon as the language has changed.
    /// </summary>
    public sealed class TranslationManager : INotifyPropertyChanged
    {
        public static readonly TranslationManager Instance = new TranslationManager();

        private TranslationManager() { }

        public string this[string key]
        {
            get { return Loc.T(key); }
        }

        public event PropertyChangedEventHandler PropertyChanged;

        internal void RaiseAll()
        {
            var handler = PropertyChanged;
            if (handler != null) { handler(this, new PropertyChangedEventArgs("Item[]")); }
        }
    }

    /// <summary>XAML markup extension: Text="{loc:Loc UI_Tab_Vehicles}" returns the text from the language file.</summary>
    [MarkupExtensionReturnType(typeof(string))]
    public sealed class LocExtension : MarkupExtension
    {
        public LocExtension() { }

        public LocExtension(string key)
        {
            Key = key;
        }

        public string Key { get; set; }

        public override object ProvideValue(IServiceProvider serviceProvider)
        {
            if (string.IsNullOrEmpty(Key)) { return ""; }
            var binding = new Binding("[" + Key + "]")
            {
                Source = TranslationManager.Instance,
                Mode = BindingMode.OneWay
            };
            return binding.ProvideValue(serviceProvider);
        }
    }
}

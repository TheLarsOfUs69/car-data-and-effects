using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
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
    /// Missing files are created from the templates embedded in the plugin. Existing files are updated with the plugin
    /// as long as nobody has edited them; edited files are never overwritten. The language always follows the one set
    /// in SimHub. A missing or empty text comes from the template of the same language, else from English.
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

        /// <summary>
        /// Sets the language folder (default: "Languages" next to the program), updates the files in it and loads them.
        /// The state file remembers which version of a file the plugin has supplied; without it, existing files are never updated.
        /// </summary>
        public static void Initialize(string languageDirectory, string stateFile = null)
        {
            lock (Sync)
            {
                var directory = string.IsNullOrWhiteSpace(languageDirectory)
                    ? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Languages")
                    : languageDirectory;
                LoadEmbeddedLocked();
                LoadExternalLocked(directory, UpdateFilesLocked(directory, stateFile));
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
                // An edited file of an earlier version may lack new texts: they come from the template of the same language
                AddMissingTexts(texts, External, code);
                AddMissingTexts(texts, Embedded, code);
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

        /// <summary>
        /// Creates missing files and updates those that are still exactly as the plugin has supplied them.
        /// Returns the names of outdated files that could not be written, so that the embedded texts are used instead.
        /// </summary>
        private static HashSet<string> UpdateFilesLocked(string directory, string stateFile)
        {
            var outdated = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var supplied = ReadState(stateFile);
            var changed = false;
            foreach (var template in EmbeddedTemplates())
            {
                var name = FileNameForCode(template.Key);
                var path = Path.Combine(directory, name);
                try
                {
                    var content = ReadTemplate(template.Value);
                    var hash = Hash(content);
                    string last;
                    supplied.TryGetValue(name, out last);
                    var exists = File.Exists(path);
                    var current = exists ? Hash(File.ReadAllBytes(path)) : null;
                    if (current != hash)
                    {
                        if (exists && current != last)
                        {
                            // SimHub already asks for texts before the plugin is initialized; the state file is not known then.
                            if (stateFile != null) { CarData.LogInfo("Language file " + name + " was edited or comes from an earlier version and is kept; missing texts come from the plugin"); }
                            continue;
                        }
                        if (exists) { outdated.Add(name); }
                        WriteFile(path, content);
                        outdated.Remove(name);
                        if (exists) { CarData.LogInfo("Language file " + name + " updated"); }
                    }
                    if (last != hash) { supplied[name] = hash; changed = true; }
                }
                catch (Exception ex)
                {
                    // No write access or similar: the embedded texts still work.
                    CarData.LogWarn("Language file " + name + " could not be written: " + ex.Message);
                }
            }
            if (changed) { WriteState(stateFile, supplied); }
            return outdated;
        }

        private static byte[] ReadTemplate(string resourceName)
        {
            using (var stream = typeof(Loc).Assembly.GetManifestResourceStream(resourceName))
            using (var memory = new MemoryStream())
            {
                stream.CopyTo(memory);
                return memory.ToArray();
            }
        }

        /// <summary>Writes through a temporary file, so that an interruption never leaves half a file.</summary>
        private static void WriteFile(string path, byte[] content)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var temp = path + ".tmp";
            try
            {
                File.WriteAllBytes(temp, content);
                if (File.Exists(path)) { File.Replace(temp, path, null); } else { File.Move(temp, path); }
            }
            finally
            {
                if (File.Exists(temp)) { File.Delete(temp); }
            }
        }

        /// <summary>Checksum of a language file; line endings and the byte order mark do not count.</summary>
        private static string Hash(byte[] content)
        {
            var text = Encoding.UTF8.GetString(content).TrimStart('\uFEFF').Replace("\r\n", "\n");
            using (var sha = SHA256.Create()) { return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-", ""); }
        }

        /// <summary>One line per file: checksum, space, file name.</summary>
        private static Dictionary<string, string> ReadState(string stateFile)
        {
            var state = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (stateFile == null || !File.Exists(stateFile)) { return state; }
                foreach (var parts in File.ReadAllLines(stateFile).Select(x => x.Split(new[] { ' ' }, 2)).Where(x => x.Length == 2)) { state[parts[1].Trim()] = parts[0]; }
            }
            catch (Exception ex) { CarData.LogWarn("State of the language files could not be read: " + ex.Message); }
            return state;
        }

        private static void WriteState(string stateFile, Dictionary<string, string> state)
        {
            if (stateFile == null) { return; }
            try { WriteFile(stateFile, Encoding.UTF8.GetBytes(string.Join("\r\n", state.Select(x => x.Value + " " + x.Key)) + "\r\n")); }
            catch (Exception ex) { CarData.LogWarn("State of the language files could not be saved: " + ex.Message); }
        }

        private static void LoadExternalLocked(string directory, HashSet<string> outdated)
        {
            External.Clear();
            if (!Directory.Exists(directory)) { return; }
            foreach (var file in Directory.GetFiles(directory, FileBaseName + "*.resx"))
            {
                var code = CodeFromFileName(Path.GetFileName(file));
                if (code == null || outdated.Contains(Path.GetFileName(file))) { continue; }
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

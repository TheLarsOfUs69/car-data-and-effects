using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace User.CarDataPlugin
{
    public enum UpdateState
    {
        /// <summary>Not checked yet.</summary>
        Unknown,
        Current,
        Available,
        /// <summary>The check has failed.</summary>
        Failed
    }

    /// <summary>What differs between the plugins.</summary>
    public sealed class UpdateSource
    {
        /// <summary>Public GitHub repository, "owner/name". Its releases have the tag "v1.2.3" and one ZIP.</summary>
        public string Repository { get; set; }
        /// <summary>"User.Example.dll"; its language files are called "User.Example*.resx" and are in the folder "Languages".</summary>
        public string PluginFile { get; set; }
        public Version Installed { get; set; }
        /// <summary>Original content of an installed language file, null if unknown. Files with own changes are kept as a copy.</summary>
        public Func<string, byte[]> ShippedFile { get; set; }
        public Action<string> Log { get; set; }

        // Only the tests use other addresses.
        internal string ApiUrl { get; set; } = "https://api.github.com/repos/";
        internal string DownloadUrl { get; set; } = "https://github.com/";
    }

    /// <summary>The newest version with the notes of all versions that are newer than the installed one.</summary>
    public sealed class UpdateOffer
    {
        public Version Version { get; internal set; }
        public IList<ReleaseNote> Notes { get; internal set; }
        internal string Url { get; set; }
        internal string Sha256 { get; set; }
    }

    /// <summary>Downloaded and checked files, not installed yet.</summary>
    public sealed class UpdatePackage
    {
        public Version Version { get; internal set; }
        internal byte[] Plugin { get; set; }
        internal IDictionary<string, byte[]> Languages { get; set; }
    }

    /// <summary>
    /// Looks for a newer release on GitHub, downloads and installs it. Nothing is downloaded or changed without a click.
    /// GitHub only gets a normal request with the name and version of the plugin.
    /// </summary>
    public sealed class UpdateService : IDisposable
    {
        private const int MaxBytes = 30 * 1024 * 1024;
        private static readonly TimeSpan Interval = TimeSpan.FromHours(24);
        private static readonly TimeSpan RetryInterval = TimeSpan.FromHours(1);

        private readonly UpdateSource _source;
        private readonly HttpClient _http;
        private readonly CancellationTokenSource _stop = new CancellationTokenSource();
        private int _checking;
        private int _started;

        public UpdateService(UpdateSource source)
        {
            _source = source;
            _http = new HttpClient(new HttpClientHandler { SslProtocols = SslProtocols.Tls12 }) { Timeout = Timeout.InfiniteTimeSpan };
            _http.DefaultRequestHeaders.UserAgent.ParseAdd(Path.GetFileNameWithoutExtension(source.PluginFile) + "/" + source.Installed);
        }

        public UpdateState State { get; internal set; }
        public UpdateOffer Offer { get; internal set; }
        /// <summary>Why the last check has failed.</summary>
        public string Error { get; private set; } = "";
        public bool IsChecking { get { return _checking != 0; } }
        public Version Installed { get { return _source.Installed; } }
        /// <summary>The new files are in place; only the restart is missing.</summary>
        public bool IsInstalled { get; private set; }

        /// <summary>Checks now and then once a day; every hour as long as it fails.</summary>
        public void Start()
        {
            if (Interlocked.Exchange(ref _started, 1) != 0) { return; }
            Task.Run(async () =>
            {
                try
                {
                    while (true)
                    {
                        await CheckAsync().ConfigureAwait(false);
                        await Task.Delay(Error.Length > 0 ? RetryInterval : Interval, _stop.Token).ConfigureAwait(false);
                    }
                }
                catch (OperationCanceledException) { }
            });
        }

        public void Dispose()
        {
            _stop.Cancel();
            _http.Dispose();
        }

        // ---------- Check ----------

        /// <summary>Never throws; the result is in <see cref="State"/>.</summary>
        public async Task CheckAsync()
        {
            if (Interlocked.Exchange(ref _checking, 1) != 0) { return; }
            try
            {
                string json;
                using (var limit = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token))
                {
                    limit.CancelAfter(TimeSpan.FromSeconds(20));
                    using (var response = await _http.GetAsync(_source.ApiUrl + _source.Repository + "/releases?per_page=100", limit.Token).ConfigureAwait(false))
                    {
                        if (!response.IsSuccessStatusCode) { throw new InvalidDataException("GitHub answered with " + (int)response.StatusCode + " " + response.ReasonPhrase + "."); }
                        json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    }
                }
                Offer = FindOffer(json);
                Error = "";
                State = Offer != null ? UpdateState.Available : UpdateState.Current;
                Log(Offer != null ? "update available: " + Offer.Version : "no update available");
            }
            catch (Exception ex)
            {
                if (_stop.IsCancellationRequested) { return; }
                Error = Describe(ex);
                // A version that has already been found is still there.
                if (Offer == null) { State = UpdateState.Failed; }
                Log("update check failed: " + Error);
            }
            finally { Interlocked.Exchange(ref _checking, 0); }
        }

        /// <summary>Null if the installed version is the newest one.</summary>
        internal UpdateOffer FindOffer(string json)
        {
            var releases = JsonConvert.DeserializeObject<JArray>(json, new JsonSerializerSettings { DateParseHandling = DateParseHandling.None });
            var newer = releases.OfType<JObject>()
                .Where(r => !(bool)r["draft"] && !(bool)r["prerelease"])
                .Select(r => new { Release = r, Version = ParseTag((string)r["tag_name"]) })
                .Where(r => r.Version != null && r.Version > Normalize(_source.Installed))
                .OrderByDescending(r => r.Version)
                .ToList();
            if (newer.Count == 0) { return null; }

            var zips = ((JArray)newer[0].Release["assets"]).OfType<JObject>().Where(a => ((string)a["name"]).EndsWith(".zip", StringComparison.OrdinalIgnoreCase)).ToList();
            if (zips.Count != 1) { throw new InvalidDataException("Version " + newer[0].Version + " has no ZIP file."); }
            var url = (string)zips[0]["browser_download_url"] ?? "";
            var digest = (string)zips[0]["digest"] ?? "";
            if (!url.StartsWith(_source.DownloadUrl + _source.Repository + "/releases/download/", StringComparison.OrdinalIgnoreCase)) { throw new InvalidDataException("Unexpected download address."); }
            if (!digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) { throw new InvalidDataException("GitHub provides no checksum."); }

            var notes = new List<ReleaseNote>();
            foreach (var entry in newer)
            {
                var date = (string)entry.Release["published_at"] ?? "";
                notes.AddRange(ReleaseNote.Parse("## [" + entry.Version + "] - " + date.Split('T')[0] + "\n\n" + (string)entry.Release["body"], null));
            }
            return new UpdateOffer { Version = newer[0].Version, Notes = notes, Url = url, Sha256 = digest.Substring("sha256:".Length) };
        }

        private static Version ParseTag(string tag)
        {
            Version version;
            return tag != null && Version.TryParse(tag.TrimStart('v', 'V'), out version) ? Normalize(version) : null;
        }

        /// <summary>1.2.0 and 1.2.0.0 are the same version.</summary>
        private static Version Normalize(Version version)
        {
            return new Version(version.Major, version.Minor, Math.Max(0, version.Build));
        }

        // ---------- Download ----------

        /// <summary>Loads the ZIP into the memory and checks it. Throws if anything is wrong; nothing has been changed then.</summary>
        /// <param name="progress">From 0 to 1.</param>
        public async Task<UpdatePackage> DownloadAsync(UpdateOffer offer, IProgress<double> progress, CancellationToken token)
        {
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token, token))
            {
                limit.CancelAfter(TimeSpan.FromMinutes(5));
                using (var response = await _http.GetAsync(offer.Url, HttpCompletionOption.ResponseHeadersRead, limit.Token).ConfigureAwait(false))
                {
                    if (!response.IsSuccessStatusCode) { throw new InvalidDataException("GitHub answered with " + (int)response.StatusCode + " " + response.ReasonPhrase + "."); }
                    var length = response.Content.Headers.ContentLength ?? 0;
                    var data = new MemoryStream();
                    using (var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    // Reading does not react to the token by itself.
                    using (limit.Token.Register(response.Dispose))
                    {
                        var buffer = new byte[64 * 1024];
                        try
                        {
                            int count;
                            while ((count = await stream.ReadAsync(buffer, 0, buffer.Length, limit.Token).ConfigureAwait(false)) > 0)
                            {
                                data.Write(buffer, 0, count);
                                if (data.Length > MaxBytes) { throw new InvalidDataException("The file is too large."); }
                                if (length > 0 && progress != null) { progress.Report(Math.Min(1, (double)data.Length / length)); }
                            }
                        }
                        catch (Exception) when (limit.IsCancellationRequested) { throw new OperationCanceledException(token); }
                    }
                    return Unpack(offer, data.ToArray());
                }
            }
        }

        private UpdatePackage Unpack(UpdateOffer offer, byte[] zip)
        {
            using (var sha = SHA256.Create())
            {
                var hash = BitConverter.ToString(sha.ComputeHash(zip)).Replace("-", "");
                if (!string.Equals(hash, offer.Sha256, StringComparison.OrdinalIgnoreCase)) { throw new InvalidDataException("The file is incomplete or damaged."); }
            }
            var package = new UpdatePackage { Version = offer.Version, Languages = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase) };
            var name = Path.GetFileNameWithoutExtension(_source.PluginFile);
            using (var archive = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read))
            {
                foreach (var entry in archive.Entries)
                {
                    // Only the files of this plugin, everything else is ignored.
                    var path = entry.FullName.Replace('\\', '/');
                    var file = path.Substring(path.LastIndexOf('/') + 1);
                    if (string.Equals(path, _source.PluginFile, StringComparison.OrdinalIgnoreCase)) { package.Plugin = Read(entry); }
                    else if (string.Equals(path, "Languages/" + file, StringComparison.OrdinalIgnoreCase) && file.EndsWith(".resx", StringComparison.OrdinalIgnoreCase)
                        && file.StartsWith(name + ".", StringComparison.OrdinalIgnoreCase) && file.IndexOfAny(Path.GetInvalidFileNameChars()) < 0)
                    {
                        package.Languages[file] = Read(entry);
                    }
                }
            }
            if (package.Plugin == null) { throw new InvalidDataException("The ZIP does not contain the plugin."); }
            CheckPlugin(package.Plugin, name, offer.Version);
            return package;
        }

        private static byte[] Read(ZipArchiveEntry entry)
        {
            if (entry.Length > MaxBytes) { throw new InvalidDataException("The file is too large."); }
            using (var stream = entry.Open())
            using (var data = new MemoryStream())
            {
                stream.CopyTo(data);
                return data.ToArray();
            }
        }

        private static void CheckPlugin(byte[] plugin, string name, Version version)
        {
            var path = Path.GetTempFileName();
            try
            {
                File.WriteAllBytes(path, plugin);
                var assembly = AssemblyName.GetAssemblyName(path);
                if (assembly.Name != name || Normalize(assembly.Version) != version) { throw new InvalidDataException("The ZIP contains " + assembly.Name + " " + assembly.Version + "."); }
            }
            finally { File.Delete(path); }
        }

        // ---------- Installation ----------

        /// <summary>
        /// Replaces the files in the folder of SimHub. Windows allows to rename a DLL in use, so the running one stays as "….dll.previous".
        /// Throws if it does not work; the previous DLL is in place then.
        /// </summary>
        public void Install(UpdatePackage package, string folder)
        {
            var target = Path.Combine(folder, _source.PluginFile);
            var staged = target + ".new";
            var previous = target + ".previous";
            try
            {
                File.WriteAllBytes(staged, package.Plugin);
                File.Delete(previous);
                var moved = File.Exists(target);
                if (moved) { File.Move(target, previous); }
                try { File.Move(staged, target); }
                catch
                {
                    if (moved) { File.Move(previous, target); }
                    throw;
                }
            }
            catch (Exception ex)
            {
                try { File.Delete(staged); } catch (Exception) { }
                Log("update could not be installed: " + ex.Message);
                throw;
            }
            IsInstalled = true;
            // Without them, new texts appear in English, so this is no reason to undo the update.
            foreach (var language in package.Languages)
            {
                try { InstallLanguage(Path.Combine(folder, "Languages"), language.Key, language.Value); }
                catch (Exception ex) { Log("language file " + language.Key + " could not be replaced: " + ex.Message); }
            }
            Log("update to " + package.Version + " installed");
        }

        private void InstallLanguage(string folder, string name, byte[] content)
        {
            var path = Path.Combine(folder, name);
            if (File.Exists(path))
            {
                var installed = File.ReadAllBytes(path);
                if (installed.SequenceEqual(content)) { return; }
                var shipped = _source.ShippedFile != null ? _source.ShippedFile(name) : null;
                if (shipped == null || !installed.SequenceEqual(shipped))
                {
                    var copy = path + ".own-" + Normalize(_source.Installed);
                    File.Copy(path, copy, true);
                    Log("changed language file kept as " + Path.GetFileName(copy));
                }
            }
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(path, content);
        }

        // ---------- Restart ----------

        /// <summary>
        /// Uses the restart of SimHub itself: it saves all settings, ends the plugins and starts again with the same rights. It is not part of the
        /// official interface. False if it does not exist (any more) or SimHub refuses, e.g. because of an unsaved dashboard.
        /// </summary>
        public bool RestartSimHub()
        {
            try
            {
                var window = Application.Current != null ? Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.GetType().FullName == "SimHubWPF.MainWindow") : null;
                var exit = window != null
                    ? window.GetType().GetMethod("Exit", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public, null, new[] { typeof(bool), typeof(bool), typeof(string) }, null)
                    : null;
                if (exit == null)
                {
                    Log("SimHub cannot be restarted automatically");
                    return false;
                }
                Log("restarting SimHub");
                return exit.Invoke(window, new object[] { true, false, "show" }) as bool? == true;
            }
            catch (Exception ex)
            {
                Log("restart failed: " + ex.GetBaseException().Message);
                return false;
            }
        }

        internal static string Describe(Exception ex)
        {
            return ex is OperationCanceledException ? "GitHub did not answer in time." : ex.GetBaseException().Message;
        }

        private void Log(string text)
        {
            if (_source.Log != null) { _source.Log(text); }
        }
    }
}

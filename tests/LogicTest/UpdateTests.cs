using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using User.CarDataPlugin;

namespace LogicTest
{
    internal static class UpdateTests
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibrary(string path);

        [DllImport("kernel32.dll")]
        private static extern bool FreeLibrary(IntPtr module);

        public static async Task Run(string root, Action<bool, string> check)
        {
            await Checks(check);
            await Downloads(check);
            await Installs(root, check);
        }

        private static async Task Checks(Action<bool, string> check)
        {
            using (var git = new FakeGitHub())
            {
                git.Add("v0.6.0", "- old");
                git.Add("v0.7.0", "- installed");
                using (var service = git.Client("0.7.0.0"))
                {
                    check(service.State == UpdateState.Unknown, "no state before the check");
                    await service.CheckAsync();
                    check(service.State == UpdateState.Current && service.Offer == null && service.Error == "", "the installed version is the newest: " + service.State + " " + service.Error);
                    check(git.UserAgent == "User.CarData/0.7.0.0", "only name and version are sent: " + git.UserAgent);

                    git.Add("v0.10.0", "### Added\n\n- ten");
                    git.Add("v0.9.0", "- nine");
                    git.Add("v1.0.0", "- draft", draft: true);
                    git.Add("v1.1.0", "- preview", prerelease: true);
                    git.Add("nightly", "- no version");
                    await service.CheckAsync();
                    check(service.State == UpdateState.Available && service.Offer.Version == new Version(0, 10, 0), "newest version, without drafts and previews");
                    check(string.Join(",", service.Offer.Notes.Select(n => n.Version + " " + n.Date)) == "0.10.0 2027-01-02,0.9.0 2027-01-02", "notes of all newer versions, newest first");
                    check(service.Offer.Notes[0].Lines.Count == 2 && service.Offer.Notes[0].Lines[1].Text == "ten", "content of the notes");

                    git.Status = 403;
                    await service.CheckAsync();
                    check(service.State == UpdateState.Available && service.Error.Contains("403"), "a found version stays available");
                }
                using (var service = git.Client("0.7.0"))
                {
                    await service.CheckAsync();
                    check(service.State == UpdateState.Failed && service.Error.Contains("403"), "failed check: " + service.Error);
                    git.Status = 200;
                    await service.CheckAsync();
                    check(service.State == UpdateState.Available && service.Error == "", "works again");
                }
                var asset = (JObject)((JArray)git.Releases[2]["assets"])[0];
                var url = asset["browser_download_url"];
                asset["browser_download_url"] = "https://example.com/evil.zip";
                using (var service = git.Client("0.7.0"))
                {
                    await service.CheckAsync();
                    check(service.State == UpdateState.Failed, "foreign download address is refused");
                    asset["browser_download_url"] = url;
                    asset["digest"] = null;
                    await service.CheckAsync();
                    check(service.State == UpdateState.Failed, "no download without a checksum");
                }
            }
            using (var service = new UpdateService(new UpdateSource { Repository = "a/b", PluginFile = FakeGitHub.PluginFile, Installed = new Version(1, 0, 0), ApiUrl = "http://localhost:1/" }))
            {
                await service.CheckAsync();
                check(service.State == UpdateState.Failed && service.Error.Length > 0, "no connection: " + service.Error);
            }
        }

        private static async Task Downloads(Action<bool, string> check)
        {
            using (var git = new FakeGitHub())
            {
                var good = FakeGitHub.Pack(FakeGitHub.PluginFile, FakeGitHub.Dll("9.9.9.0"), "Languages\\User.CarData.resx", "en", "Languages/User.CarData.de-DE.resx", "de",
                    "Languages/User.Other.resx", "x", "../User.CarData.evil.resx", "x", "LICENSE.txt", "x");
                Func<byte[], string, Task<string>> load = async (zip, hash) =>
                {
                    git.Zip = zip;
                    git.Releases.Clear();
                    git.Add("v9.9.9", "- new", hash: hash);
                    using (var service = git.Client("0.7.0"))
                    {
                        await service.CheckAsync();
                        try
                        {
                            var package = await service.DownloadAsync(service.Offer, null, CancellationToken.None);
                            return "ok " + package.Version + " " + string.Join(",", package.Languages.Keys.OrderBy(x => x));
                        }
                        catch (Exception ex) { return "failed: " + ex.GetBaseException().Message; }
                    }
                };
                var result = await load(good, null);
                check(result == "ok 9.9.9 User.CarData.de-DE.resx,User.CarData.resx", "only the files of the plugin: " + result);
                check((await load(good, new string('0', 64))).Contains("damaged"), "wrong checksum");
                check((await load(new byte[] { 1, 2, 3 }, null)).StartsWith("failed"), "no ZIP");
                check((await load(FakeGitHub.Pack("readme.txt", "x"), null)).Contains("does not contain"), "ZIP without the plugin");
                check((await load(FakeGitHub.Pack(FakeGitHub.PluginFile, FakeGitHub.Dll("9.9.8.0")), null)).Contains("9.9.8"), "DLL with another version");
                check((await load(FakeGitHub.Pack(FakeGitHub.PluginFile, FakeGitHub.Dll("9.9.9.0", "User.Other")), null)).Contains("User.Other"), "DLL of another plugin");
                check((await load(FakeGitHub.Pack(FakeGitHub.PluginFile, "text"), null)).StartsWith("failed"), "no DLL");
                git.CutAt = 100;
                result = await load(good, null);
                check(result.StartsWith("failed"), "interrupted download: " + result);
                git.CutAt = -1;
                git.Hangs = true;
                using (var service = git.Client("0.7.0"))
                using (var cancel = new CancellationTokenSource(500))
                {
                    await service.CheckAsync();
                    var started = DateTime.UtcNow;
                    var cancelled = false;
                    try { await service.DownloadAsync(service.Offer, null, cancel.Token); }
                    catch (OperationCanceledException) { cancelled = true; }
                    check(cancelled && DateTime.UtcNow - started < TimeSpan.FromSeconds(4), "a hanging download can be cancelled");
                }
            }
        }

        private static async Task Installs(string root, Action<bool, string> check)
        {
            var folder = Path.Combine(root, "SimHub");
            var languages = Path.Combine(folder, "Languages");
            Directory.CreateDirectory(languages);
            var target = Path.Combine(folder, FakeGitHub.PluginFile);
            Func<string, string> text = name => File.ReadAllText(Path.Combine(languages, name));
            byte[] old = FakeGitHub.Dll("0.7.0.0"), fresh = FakeGitHub.Dll("9.9.9.0");
            using (var git = new FakeGitHub { Zip = FakeGitHub.Pack(FakeGitHub.PluginFile, fresh, "Languages/User.CarData.resx", "new", "Languages/User.CarData.de-DE.resx", "neu", "Languages/User.CarData.fr-FR.resx", "nouveau") })
            {
                git.Add("v9.9.9", "- new");
                using (var service = git.Client("0.7.0", name => name == "User.CarData.fr-FR.resx" ? null : System.Text.Encoding.UTF8.GetBytes("shipped")))
                {
                    await service.CheckAsync();
                    var package = await service.DownloadAsync(service.Offer, null, CancellationToken.None);

                    // Replacing is not possible: everything stays as it is.
                    File.WriteAllBytes(target, old);
                    File.WriteAllText(Path.Combine(languages, "User.CarData.resx"), "shipped");
                    File.WriteAllText(Path.Combine(languages, "User.CarData.de-DE.resx"), "own");
                    var failed = false;
                    using (File.Open(target, FileMode.Open, FileAccess.Read, FileShare.Read))
                    {
                        try { service.Install(package, folder); } catch (IOException) { failed = true; }
                    }
                    check(failed && !service.IsInstalled && File.ReadAllBytes(target).SequenceEqual(old) && Directory.GetFiles(folder).Length == 1 && text("User.CarData.resx") == "shipped", "failed installation changes nothing");

                    // Like in SimHub, the DLL is loaded.
                    File.WriteAllBytes(target + ".previous", new byte[] { 1 });
                    var module = LoadLibrary(target);
                    check(module != IntPtr.Zero, "DLL loaded");
                    var locked = false;
                    try { File.WriteAllBytes(target, old); } catch (IOException) { locked = true; }
                    check(locked, "the running DLL is locked");
                    service.Install(package, folder);
                    check(service.IsInstalled && File.ReadAllBytes(target).SequenceEqual(fresh) && File.ReadAllBytes(target + ".previous").SequenceEqual(old), "running DLL replaced, the previous one is kept");
                    check(Directory.GetFiles(folder, "*.dll").Length == 1, "SimHub does not find the previous DLL");
                    check(text("User.CarData.resx") == "new" && text("User.CarData.de-DE.resx") == "neu" && text("User.CarData.fr-FR.resx") == "nouveau", "language files replaced");
                    check(text("User.CarData.de-DE.resx.own-0.7.0") == "own" && Directory.GetFiles(languages).Length == 4, "only the changed language file is kept as a copy");
                    FreeLibrary(module);
                    check(!service.RestartSimHub(), "no restart outside of SimHub");
                }
            }
        }
    }
}

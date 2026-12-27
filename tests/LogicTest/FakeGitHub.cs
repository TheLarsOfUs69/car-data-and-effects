using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Reflection.Emit;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using User.CarDataPlugin;

namespace LogicTest
{
    /// <summary>Imitates the two addresses of GitHub that the update uses.</summary>
    internal sealed class FakeGitHub : IDisposable
    {
        public const string Repository = "owner/plugin";
        public const string PluginFile = "User.CarData.dll";
        private readonly HttpListener _listener = new HttpListener();
        private readonly string _url;

        public FakeGitHub()
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            _url = "http://localhost:" + ((IPEndPoint)probe.LocalEndpoint).Port + "/";
            probe.Stop();
            _listener.Prefixes.Add(_url);
            _listener.Start();
            Task.Run(Serve);
        }

        public JArray Releases { get; } = new JArray();
        public int Status { get; set; } = 200;
        public byte[] Zip { get; set; } = new byte[0];
        /// <summary>The connection is closed after this number of bytes.</summary>
        public int CutAt { get; set; } = -1;
        /// <summary>The download stops until it is cancelled.</summary>
        public bool Hangs { get; set; }
        public string UserAgent { get; private set; }

        public void Add(string tag, string body, bool draft = false, bool prerelease = false, string hash = null)
        {
            Releases.Add(new JObject
            {
                ["tag_name"] = tag, ["draft"] = draft, ["prerelease"] = prerelease, ["published_at"] = "2027-01-02T10:00:00Z", ["body"] = body,
                ["assets"] = new JArray(new JObject
                {
                    ["name"] = "Plugin-" + tag + ".zip", ["digest"] = "sha256:" + (hash ?? Hash(Zip)),
                    ["browser_download_url"] = _url + Repository + "/releases/download/" + tag + "/Plugin.zip"
                })
            });
        }

        public UpdateService Client(string installed, Func<string, byte[]> shipped = null, Action<string> log = null)
        {
            return new UpdateService(new UpdateSource
            {
                Repository = Repository, PluginFile = PluginFile, Installed = new Version(installed), ShippedFile = shipped, Log = log,
                ApiUrl = _url + "repos/", DownloadUrl = _url
            });
        }

        public static string Hash(byte[] data)
        {
            using (var sha = SHA256.Create()) { return BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "").ToLowerInvariant(); }
        }

        /// <summary>An empty DLL with this name and version.</summary>
        public static byte[] Dll(string version, string name = "User.CarData")
        {
            var folder = Path.Combine(Path.GetTempPath(), "CarData-dll-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                // In a domain of its own, as SimHub looks through all assemblies of the current one.
                var domain = AppDomain.CreateDomain("dll", null, AppDomain.CurrentDomain.SetupInformation);
                try
                {
                    domain.SetData("dll", new[] { name, version, folder });
                    domain.DoCallBack(BuildDll);
                }
                finally { AppDomain.Unload(domain); }
                return File.ReadAllBytes(Path.Combine(folder, name + ".dll"));
            }
            finally { Directory.Delete(folder, true); }
        }

        private static void BuildDll()
        {
            var data = (string[])AppDomain.CurrentDomain.GetData("dll");
            var assembly = AppDomain.CurrentDomain.DefineDynamicAssembly(new AssemblyName(data[0]) { Version = new Version(data[1]) }, AssemblyBuilderAccess.Save, data[2]);
            assembly.DefineDynamicModule(data[0], data[0] + ".dll");
            assembly.Save(data[0] + ".dll");
        }

        public static byte[] Pack(params object[] namesAndContents)
        {
            using (var data = new MemoryStream())
            {
                using (var zip = new ZipArchive(data, ZipArchiveMode.Create, true))
                {
                    for (var i = 0; i < namesAndContents.Length; i += 2)
                    {
                        var content = namesAndContents[i + 1] as byte[] ?? Encoding.UTF8.GetBytes((string)namesAndContents[i + 1]);
                        using (var stream = zip.CreateEntry((string)namesAndContents[i]).Open()) { stream.Write(content, 0, content.Length); }
                    }
                }
                return data.ToArray();
            }
        }

        private async Task Serve()
        {
            while (_listener.IsListening)
            {
                HttpListenerContext context;
                try { context = await _listener.GetContextAsync(); }
                catch (Exception) { return; }
                var ignored = Task.Run(() => Answer(context));
            }
        }

        private void Answer(HttpListenerContext context)
        {
            try
            {
                UserAgent = context.Request.UserAgent;
                context.Response.StatusCode = Status;
                var isList = context.Request.Url.AbsolutePath == "/repos/" + Repository + "/releases";
                var data = isList ? Encoding.UTF8.GetBytes(Releases.ToString()) : Zip;
                context.Response.ContentLength64 = data.Length;
                if (!isList && (Hangs || CutAt >= 0))
                {
                    context.Response.OutputStream.Write(data, 0, Math.Max(1, CutAt));
                    context.Response.OutputStream.Flush();
                    for (var i = 0; Hangs && i < 200 && _listener.IsListening; i++) { Thread.Sleep(50); }
                    context.Response.Abort();
                    return;
                }
                context.Response.OutputStream.Write(data, 0, data.Length);
                context.Response.Close();
            }
            catch (Exception) { }
        }

        public void Dispose()
        {
            _listener.Close();
        }
    }
}

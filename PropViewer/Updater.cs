using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace PropViewer
{
    internal class UpdateInfo
    {
        public bool Available;
        public string Version;
        public string Tag;
        public string DownloadUrl;
        public string Error;
    }

    // Looks for a newer PropViewer release on GitHub. All failures are silent:
    // an offline machine must still be able to use the program.
    internal static class Updater
    {
        const string ApiUrl = "https://api.github.com/repos/votekickAlex/CodeWalker/releases?per_page=30";
        const string ReleasesUrl = "https://github.com/votekickAlex/CodeWalker/releases";
        const string TagPrefix = "PropViewer-v";
        const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\PropViewer";

        class GhRelease
        {
            public string tag_name { get; set; }
            public bool draft { get; set; }
            public bool prerelease { get; set; }
            public GhAsset[] assets { get; set; }
        }

        class GhAsset
        {
            public string name { get; set; }
            public string browser_download_url { get; set; }
        }

        public static void CheckAsync(Action<UpdateInfo> done)
        {
            Task.Factory.StartNew(Check, TaskCreationOptions.LongRunning)
                .ContinueWith(t =>
                {
                    var info = t.Result ?? new UpdateInfo();
                    try { done(info); } catch { }
                }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        static UpdateInfo Check()
        {
            try
            {
                var request = (HttpWebRequest)WebRequest.Create(ApiUrl);
                request.UserAgent = "PropViewer";
                request.Accept = "application/vnd.github+json";
                request.Timeout = 8000;
                request.ReadWriteTimeout = 8000;

                string json;
                using (var response = (HttpWebResponse)request.GetResponse())
                using (var reader = new StreamReader(response.GetResponseStream()))
                    json = reader.ReadToEnd();

                var releases = new JavaScriptSerializer().Deserialize<List<GhRelease>>(json);
                if (releases == null) return new UpdateInfo();

                Version current;
                if (!Version.TryParse(Program.Version, out current)) current = new Version(0, 0, 0);

                foreach (var r in releases)
                {
                    if (r == null || r.draft || r.prerelease || string.IsNullOrEmpty(r.tag_name)) continue;
                    if (!r.tag_name.StartsWith(TagPrefix, StringComparison.OrdinalIgnoreCase)) continue;

                    var versionText = r.tag_name.Substring(TagPrefix.Length);
                    Version latest;
                    if (!Version.TryParse(versionText, out latest) || latest <= current) continue;

                    var setupName = "PropViewer_" + versionText + "_x64-setup.exe";
                    string url = null;
                    if (r.assets != null)
                    {
                        foreach (var a in r.assets)
                        {
                            if (a == null || string.IsNullOrEmpty(a.name) || string.IsNullOrEmpty(a.browser_download_url)) continue;
                            if (a.name.Equals(setupName, StringComparison.OrdinalIgnoreCase) ||
                                a.name.EndsWith("_x64-setup.exe", StringComparison.OrdinalIgnoreCase))
                            {
                                url = a.browser_download_url;
                                break;
                            }
                        }
                    }

                    return new UpdateInfo { Available = true, Version = versionText, Tag = r.tag_name, DownloadUrl = url };
                }
                return new UpdateInfo();
            }
            catch (Exception ex)
            {
                return new UpdateInfo { Error = ex.Message };
            }
        }

        // Downloads the NSIS setup in the background and runs it silently.
        // /D= (must be the last argument) keeps a custom install folder.
        public static void LaunchInstaller(UpdateInfo info)
        {
            var url = info != null ? info.DownloadUrl : null;
            if (string.IsNullOrEmpty(url))
            {
                try { Process.Start(ReleasesUrl); } catch { }
                return;
            }

            Task.Factory.StartNew(() =>
            {
                try
                {
                    var temp = Path.Combine(Path.GetTempPath(), "PropViewer-" + info.Version + "-setup.exe");
                    using (var wc = new WebClient())
                    {
                        wc.Headers.Add("User-Agent", "PropViewer");
                        wc.DownloadFile(url, temp);
                    }

                    var args = "/S";
                    var installDir = ReadInstallDir();
                    if (!string.IsNullOrEmpty(installDir)) args += " /D=" + installDir;
                    Process.Start(new ProcessStartInfo(temp) { Arguments = args, UseShellExecute = true });
                }
                catch
                {
                    try { Process.Start(ReleasesUrl); } catch { }
                }
            }, TaskCreationOptions.LongRunning);
        }

        static string ReadInstallDir()
        {
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                try
                {
                    using (var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view))
                    using (var key = root.OpenSubKey(UninstallKey))
                    {
                        var v = key != null ? key.GetValue("InstallLocation") as string : null;
                        if (!string.IsNullOrEmpty(v)) return v.TrimEnd('\\');
                    }
                }
                catch { }
            }
            return null;
        }
    }
}

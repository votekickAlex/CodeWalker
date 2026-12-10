using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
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

        static void Report(Action<string> status, string message)
        {
            try { if (status != null) status(message); } catch { }
        }

        static void Download(string url, string path, Action<string> status)
        {
            var request = (HttpWebRequest)WebRequest.Create(url);
            request.UserAgent = "PropViewer";
            request.Timeout = 30000;
            request.ReadWriteTimeout = 30000;

            using (var response = (HttpWebResponse)request.GetResponse())
            using (var source = response.GetResponseStream())
            using (var target = File.Create(path))
            {
                long total = response.ContentLength;
                long done = 0;
                int lastPercent = -1;
                var buf = new byte[16384];
                int n;
                while ((n = source.Read(buf, 0, buf.Length)) > 0)
                {
                    target.Write(buf, 0, n);
                    done += n;
                    if (total > 0)
                    {
                        int percent = (int)(100 * done / total);
                        if (percent != lastPercent)
                        {
                            lastPercent = percent;
                            Report(status, "Downloading update... " + percent + "%");
                        }
                    }
                }
            }
        }

        static string PsQuote(string s)
        {
            return "'" + (s ?? "").Replace("'", "''") + "'";
        }

        // The installer kills PropViewer.exe, so the relaunch must live in a separate process.
        static string WriteUpdateScript(string setup, string installDir)
        {
            var exe = string.IsNullOrEmpty(installDir)
                ? Application.ExecutablePath
                : Path.Combine(installDir, "PropViewer.exe");
            var args = "/S";
            if (!string.IsNullOrEmpty(installDir)) args += " /D=\"" + installDir + "\"";

            var sb = new StringBuilder();
            sb.AppendLine("$setup = " + PsQuote(setup));
            sb.AppendLine("$exe = " + PsQuote(exe));
            sb.AppendLine("$installArgs = " + PsQuote(args));
            sb.AppendLine("Start-Process -FilePath $setup -ArgumentList $installArgs -Wait");
            sb.AppendLine("Start-Sleep -Seconds 2");
            sb.AppendLine("Start-Process -FilePath $exe");

            var script = Path.Combine(Path.GetTempPath(), "PropViewer-update.ps1");
            File.WriteAllText(script, sb.ToString());
            return script;
        }

        static void StartUpdateHelper(string script)
        {
            var psi = new ProcessStartInfo("powershell.exe")
            {
                Arguments = "-NoProfile -ExecutionPolicy Bypass -File \"" + script + "\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };
            Process.Start(psi);
        }

        // Downloads the NSIS setup, starts it silently and relaunches the app afterwards.
        // /D= (must be the last installer argument) keeps a custom install folder.
        public static void LaunchInstaller(UpdateInfo info, Action<string> status)
        {
            var url = info != null ? info.DownloadUrl : null;
            if (string.IsNullOrEmpty(url))
            {
                Report(status, "Update: no download link, opening the releases page.");
                try { Process.Start(ReleasesUrl); } catch { }
                return;
            }

            Task.Factory.StartNew(() =>
            {
                try
                {
                    var version = info.Version;
                    var temp = Path.Combine(Path.GetTempPath(), "PropViewer-" + version + "-setup.exe");
                    Report(status, "Downloading update " + version + "...");
                    Download(url, temp, status);

                    var installDir = ReadInstallDir();
                    var script = WriteUpdateScript(temp, installDir);
                    Report(status, "Installing update " + version + ". The program will close and restart.");
                    StartUpdateHelper(script);
                }
                catch (Exception ex)
                {
                    Report(status, "Update failed: " + ex.Message);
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

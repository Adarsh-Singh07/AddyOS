// Preinstalled Store apps that are safe to remove, through Windows' own PackageManager for this user only.
// Only the names listed here are ever shown or removed, so the Store, shell, Edge, WebView, runtimes and drivers can't be.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace MacDock
{
    sealed class PcApp { public string FullName, Name, Category; public bool Recommended, Picked; public long Bytes; }

    static class PcBloat
    {
        // package name, shown name, category, "1" = recommended
        static readonly string[][] Known =
        {
            new[] { "Microsoft.BingNews", "News", "News and weather", "1" },
            new[] { "Microsoft.BingWeather", "MSN Weather", "News and weather", "0" },
            new[] { "Microsoft.BingSearch", "Bing Search", "Search", "1" },
            new[] { "Microsoft.549981C3F5F10", "Cortana", "Assistant", "1" },
            new[] { "Microsoft.Copilot", "Copilot", "Assistant", "0" },
            new[] { "Microsoft.GetHelp", "Get Help", "Help", "1" },
            new[] { "Microsoft.Getstarted", "Tips", "Help", "1" },
            new[] { "Microsoft.WindowsFeedbackHub", "Feedback Hub", "Help", "1" },
            new[] { "MicrosoftCorporationII.QuickAssist", "Quick Assist", "Help", "0" },
            new[] { "Microsoft.MicrosoftSolitaireCollection", "Solitaire Collection", "Games", "1" },
            new[] { "Microsoft.GamingApp", "Xbox", "Games", "0" },
            new[] { "Microsoft.XboxApp", "Xbox Console Companion", "Games", "1" },
            new[] { "king.com.CandyCrushSaga", "Candy Crush Saga", "Games", "1" },
            new[] { "king.com.CandyCrushSodaSaga", "Candy Crush Soda Saga", "Games", "1" },
            new[] { "Microsoft.MicrosoftOfficeHub", "Microsoft 365 (Office hub)", "Productivity", "1" },
            new[] { "Microsoft.Office.OneNote", "OneNote for Windows 10", "Productivity", "0" },
            new[] { "Microsoft.Todos", "To Do", "Productivity", "0" },
            new[] { "Microsoft.PowerAutomateDesktop", "Power Automate", "Productivity", "1" },
            new[] { "Microsoft.MicrosoftStickyNotes", "Sticky Notes", "Productivity", "0" },
            new[] { "Microsoft.Windows.DevHome", "Dev Home", "Developer", "1" },
            new[] { "Microsoft.People", "People", "Communication", "1" },
            new[] { "Microsoft.SkypeApp", "Skype", "Communication", "1" },
            new[] { "MicrosoftTeams", "Teams (personal)", "Communication", "1" },
            new[] { "microsoft.windowscommunicationsapps", "Mail and Calendar", "Communication", "0" },
            new[] { "Microsoft.OutlookForWindows", "Outlook (new)", "Communication", "0" },
            new[] { "Microsoft.YourPhone", "Phone Link", "Communication", "0" },
            new[] { "Microsoft.ZuneMusic", "Media Player", "Media", "0" },
            new[] { "Microsoft.ZuneVideo", "Films & TV", "Media", "1" },
            new[] { "Clipchamp.Clipchamp", "Clipchamp", "Media", "1" },
            new[] { "Microsoft.WindowsSoundRecorder", "Sound Recorder", "Media", "0" },
            new[] { "Microsoft.WindowsCamera", "Camera", "Media", "0" },
            new[] { "Microsoft.Windows.Photos", "Photos", "Media", "0" },
            new[] { "Microsoft.Paint", "Paint", "Utilities", "0" },
            new[] { "Microsoft.WindowsAlarms", "Clock", "Utilities", "0" },
            new[] { "Microsoft.WindowsMaps", "Maps", "Utilities", "1" },
            new[] { "Microsoft.MixedReality.Portal", "Mixed Reality Portal", "3D", "1" },
            new[] { "Microsoft.Microsoft3DViewer", "3D Viewer", "3D", "1" },
            new[] { "Microsoft.3DBuilder", "3D Builder", "3D", "1" },
            new[] { "MicrosoftCorporationII.MicrosoftFamily", "Family", "Family", "1" },
            new[] { "SpotifyAB.SpotifyMusic", "Spotify", "Third party", "0" },
            new[] { "4DF9E0F8.Netflix", "Netflix", "Third party", "0" },
            new[] { "BytedancePte.Ltd.TikTok", "TikTok", "Third party", "1" },
            new[] { "Facebook.Facebook", "Facebook", "Third party", "1" },
            new[] { "Facebook.InstagramBeta", "Instagram", "Third party", "0" },
            new[] { "AmazonVideo.PrimeVideo", "Prime Video", "Third party", "0" },
            new[] { "Disney.37853FC22B2CE", "Disney+", "Third party", "0" },
            new[] { "7EE7776C.LinkedInforWindows", "LinkedIn", "Third party", "1" }
        };

        static string[] Row(string name) { return Known.FirstOrDefault(k => k[0].Equals(name, StringComparison.OrdinalIgnoreCase)); }

        public static List<PcApp> List()
        {
            var list = new List<PcApp>();
            var pm = new Windows.Management.Deployment.PackageManager();
            foreach (var p in pm.FindPackagesForUser(string.Empty))
            {
                try
                {
                    string[] k = Row(p.Id.Name);
                    if (k == null || p.IsFramework || p.IsResourcePackage || p.SignatureKind == Windows.ApplicationModel.PackageSignatureKind.System) continue;
                    var a = new PcApp { FullName = p.Id.FullName, Name = k[1], Category = k[2], Recommended = k[3] == "1" };
                    try { a.Bytes = PcData.FolderSize(p.InstalledLocation.Path); } catch (Exception ex) { Program.Log("PC Manager size " + a.Name + ": " + ex.Message); }
                    list.Add(a);
                }
                catch (Exception ex) { Program.Log("PC Manager apps: " + ex.Message); }
            }
            return list.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        // null when removed, otherwise why not.
        public static string Remove(PcApp a, Action<double> progress)
        {
            if (Row(a.FullName.Split('_')[0]) == null) return "Not on the removable list";
            var pm = new Windows.Management.Deployment.PackageManager();
            var op = pm.RemovePackageAsync(a.FullName);
            op.Progress = (o, p) => progress(p.percentage / 100.0);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (op.Status == Windows.Foundation.AsyncStatus.Started && clock.Elapsed.TotalMinutes < 5) Thread.Sleep(100);
            if (op.Status == Windows.Foundation.AsyncStatus.Completed) return null;
            return op.ErrorCode != null ? op.ErrorCode.Message : "Windows is still removing it";
        }
    }
}

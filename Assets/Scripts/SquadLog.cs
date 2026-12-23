using System;
using System.IO;
using System.Text;
using UnityEngine;

namespace Rts.Ui
{
    /// <summary>
    /// Detailed squad log (user 2026-12-12: "buat log sebanyak mungkin untuk sistem ini"). One line per event:
    /// configure, roster/health, deaths, every shot (trooper, direction, muzzle, projectile), clip changes, formation
    /// spread and a status line per squad every 2 s. Editor: Logs/regu.log in the project. Player: regu.log next to
    /// Player.log. The Recoil side (Tools/recoil_regu.lua) writes "[regu]" lines to the Recoil infolog.txt; both carry
    /// the Recoil frame (f=) so they can be lined up.
    /// </summary>
    internal static class SquadLog
    {
        // Off while playing (2026-12-22): a crowded 4v4 wrote 390,000 flushed lines. The editor checks turn it on;
        // EXPERIMENTAL_REGU_LOG=1 turns it (and Recoil's "[regu]" lines) on for a normal editor match.
        internal static bool Enabled = Application.isEditor && Environment.GetEnvironmentVariable("EXPERIMENTAL_REGU_LOG") == "1";
        internal static int Frame;          // latest Recoil FRAME, set by Faction2Match
        private static StreamWriter writer;
        private static string path;

        internal static string FilePath
        {
            get
            {
                if (path != null) return path;
                string folder = Application.isEditor
                    ? Path.Combine(Directory.GetCurrentDirectory(), "Logs")
                    : Path.GetDirectoryName(Application.consoleLogPath) ?? Application.persistentDataPath;
                return path = Path.Combine(folder, "regu.log");
            }
        }

        internal static void Write(string text)
        {
            if (!Enabled) return;
            try
            {
                if (writer == null)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                    writer = new StreamWriter(new FileStream(FilePath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite),
                        new UTF8Encoding(false)) { AutoFlush = true };
                    writer.WriteLine($"# squad log {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
                    Application.quitting += Close;
                }
                writer.WriteLine($"t={Time.realtimeSinceStartup:0.00} f={Frame} {text}");
            }
            catch (Exception exception)
            {
                Enabled = false;
                Debug.LogWarning($"Squad log off: {exception.Message}");
            }
        }

        private static void Close()
        {
            writer?.Dispose();
            writer = null;
        }
    }
}

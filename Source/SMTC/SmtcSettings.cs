using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Verse;

namespace RimTunes.ExternalPlayer
{
    /// <summary>Snapshot of whatever external app is registered with Windows SMTC.</summary>
    public class ExternalPlayerState
    {
        public string AppId = "";
        public string Status = "Closed";
        public string Title = "";
        public string Artist = "";
        public string Album = "";
        public bool CanPlay;
        public bool CanPause;
        public bool CanNext;
        public bool CanPrev;

        public bool HasSession { get { return !string.IsNullOrEmpty(AppId); } }
        public bool IsPlaying { get { return Status == "Playing"; } }

        public ExternalPlayerState Clone()
        {
            return new ExternalPlayerState
            {
                AppId = AppId,
                Status = Status,
                Title = Title,
                Artist = Artist,
                Album = Album,
                CanPlay = CanPlay,
                CanPause = CanPause,
                CanNext = CanNext,
                CanPrev = CanPrev
            };
        }
    }

    /// <summary>Persisted options for the external player feature.</summary>
    public class SmtcSettings
    {
        public bool Enabled = true;
        public bool ShowInOverlay = true;
        public bool ShowInMainWindow = true;
        public bool ShowAlbumArt = true;
        public bool VerboseLogging = false;

        /// <summary>App id the user picked in the source switcher (empty = follow Windows).</summary>
        public string PreferredAppId = "";

        static SmtcSettings current;

        public static SmtcSettings Current
        {
            get
            {
                if (current == null) current = Load();
                return current;
            }
        }

        public static string FilePath
        {
            get
            {
                try { return Path.Combine(GenFilePaths.ConfigFolderPath, "RimTunesExternalPlayer.cfg"); }
                catch { return null; }
            }
        }

        public static SmtcSettings Load()
        {
            var settings = new SmtcSettings();
            try
            {
                string path = FilePath;
                if (path != null && File.Exists(path))
                {
                    foreach (string raw in File.ReadAllLines(path))
                    {
                        string line = raw.Trim();
                        if (line.Length == 0 || line.StartsWith("#")) continue;
                        int eq = line.IndexOf('=');
                        if (eq <= 0) continue;
                        string key = line.Substring(0, eq).Trim();
                        string value = line.Substring(eq + 1).Trim();
                        settings.Apply(key, value);
                    }
                }
            }
            catch (Exception e)
            {
                Log.Warning("[RimTunes External Player] Failed to read settings: " + e.Message);
            }
            return settings;
        }

        void Apply(string key, string value)
        {
            switch (key)
            {
                case "enabled": Enabled = ParseBool(value, Enabled); break;
                case "showInOverlay": ShowInOverlay = ParseBool(value, ShowInOverlay); break;
                case "showInMainWindow": ShowInMainWindow = ParseBool(value, ShowInMainWindow); break;
                case "showAlbumArt": ShowAlbumArt = ParseBool(value, ShowAlbumArt); break;
                case "verboseLogging": VerboseLogging = ParseBool(value, VerboseLogging); break;
                case "preferredAppId": PreferredAppId = value ?? ""; break;
            }
        }

        static bool ParseBool(string value, bool fallback)
        {
            bool parsed;
            return bool.TryParse(value, out parsed) ? parsed : fallback;
        }

        public void Save()
        {
            try
            {
                string path = FilePath;
                if (path == null) return;
                File.WriteAllLines(path, new[]
                {
                    "# RimTunes external player (Windows SMTC) settings",
                    "enabled=" + Enabled,
                    "showInOverlay=" + ShowInOverlay,
                    "showInMainWindow=" + ShowInMainWindow,
                    "showAlbumArt=" + ShowAlbumArt,
                    "verboseLogging=" + VerboseLogging,
                    "preferredAppId=" + (PreferredAppId ?? "")
                });
            }
            catch (Exception e)
            {
                Log.Warning("[RimTunes External Player] Failed to write settings: " + e.Message);
            }
        }
    }
}

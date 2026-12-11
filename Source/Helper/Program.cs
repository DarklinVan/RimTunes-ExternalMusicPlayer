using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using System.Threading;
using Windows.Media.Control;
using Windows.Storage.Streams;

internal static class Program
{
    static readonly object Gate = new object();
    static string _pendingCommand;
    static volatile bool _running = true;
    static TextReader _input;
    static TextWriter _output;

    // Empty = follow whatever Windows considers current.
    static string _selectedAppId = "";

    static int Main(string[] args)
    {
        string commandPipe = null;
        string statePipe = null;
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i] == "--in") commandPipe = args[i + 1];
            else if (args[i] == "--out") statePipe = args[i + 1];
            else if (args[i] == "--select") _selectedAppId = args[i + 1];
        }

        if (!string.IsNullOrEmpty(commandPipe) && !string.IsNullOrEmpty(statePipe))
        {
            try
            {
                var inStream = new NamedPipeClientStream(".", commandPipe, PipeDirection.In);
                inStream.Connect(10000);
                _input = new StreamReader(inStream, new UTF8Encoding(false));

                var outStream = new NamedPipeClientStream(".", statePipe, PipeDirection.Out);
                outStream.Connect(10000);
                _output = new StreamWriter(outStream, new UTF8Encoding(false)) { AutoFlush = true };
            }
            catch (Exception e)
            {
                try { Console.Error.WriteLine("pipe error: " + e.Message); } catch { }
                return 2;
            }
        }
        else
        {
            // Manual/standalone mode (no WinRT-driven stdin problem is worked around here,
            // but it is handy for piping test data in).
            _input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
            _output = Console.Out;
        }

        var stdin = new Thread(() =>
        {
            try
            {
                string line;
                while ((line = _input.ReadLine()) != null)
                {
                    line = line.Trim();
                    if (line.Length == 0) continue;
                    lock (Gate) { _pendingCommand = line; }   // raw: SELECT keeps the app id's case
                }
            }
            catch { }
            _running = false;
        }) { IsBackground = true, Name = "smtc-input" };
        stdin.Start();

        GlobalSystemMediaTransportControlsSessionManager manager = null;
        try
        {
            manager = GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask().GetAwaiter().GetResult();
        }
        catch (Exception e)
        {
            Emit("ERR|manager|" + Clean(e.Message));
        }

        Emit("READY");

        string lastState = null;
        string lastArtKey = null;
        string lastSessionList = null;
        var propertyCache = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        float lastPropertyRefresh = -1f;
        var clock = System.Diagnostics.Stopwatch.StartNew();

        while (_running)
        {
            string raw;
            lock (Gate)
            {
                raw = _pendingCommand;
                _pendingCommand = null;
            }
            string command = raw == null ? null : raw.ToUpperInvariant();
            if (command == "QUIT") break;

            try
            {
                if (manager == null)
                    manager = GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask().GetAwaiter().GetResult();

                if (raw != null && raw.StartsWith("SELECT|", StringComparison.OrdinalIgnoreCase))
                {
                    _selectedAppId = raw.Substring(7).Trim();
                    lastSessionList = null;   // force a fresh list so the client sees the new selection
                }

                var session = PickSession(manager);
                if (command != null && command != "REFRESH" && session != null) Apply(session, command);

                string state = BuildState(session);
                if (state != lastState)
                {
                    Emit(state);
                    lastState = state;
                }

                if (session != null)
                {
                    if (state != lastArtKey)
                    {
                        lastArtKey = state;
                        string art = TryReadArt(session);
                        if (art != null) Emit("ART|" + art);
                    }
                }
                else
                {
                    lastArtKey = null;
                }

                // The switcher list is refreshed at a slower cadence: reading media properties for
                // every session is expensive compared to reading the selected one.
                float seconds = clock.ElapsedMilliseconds / 1000f;
                if (seconds - lastPropertyRefresh > 1.5f)
                {
                    lastPropertyRefresh = seconds;
                    string list = BuildSessionList(manager, propertyCache);
                    if (list != lastSessionList)
                    {
                        lastSessionList = list;
                        Emit(list);
                    }
                }
            }
            catch (Exception e)
            {
                Emit("ERR|loop|" + Clean(e.Message));
            }

            Thread.Sleep(400);
        }
        return 0;
    }

    static GlobalSystemMediaTransportControlsSession PickSession(GlobalSystemMediaTransportControlsSessionManager manager)
    {
        if (manager == null) return null;

        if (!string.IsNullOrEmpty(_selectedAppId))
        {
            try
            {
                var all = manager.GetSessions();
                for (int i = 0; i < all.Count; i++)
                {
                    if (string.Equals(all[i].SourceAppUserModelId, _selectedAppId, StringComparison.OrdinalIgnoreCase))
                        return all[i];
                }
            }
            catch { }
            // The chosen app went away; fall through to the automatic choice for this tick.
        }

        var current = manager.GetCurrentSession();
        if (current != null) return current;
        GlobalSystemMediaTransportControlsSession best = null;
        var sessions = manager.GetSessions();
        for (int i = 0; i < sessions.Count; i++)
        {
            var s = sessions[i];
            if (s.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing) return s;
            if (best == null) best = s;
        }
        return best;
    }

    /// <summary>
    /// SESSIONS|&lt;count&gt;                 begins the list
    /// SESSION|app|status|title|artist|album|canPlay|canPause|canNext|canPrev
    /// SESSIONEND|&lt;appId the client should show as selected&gt;
    /// </summary>
    static string BuildSessionList(GlobalSystemMediaTransportControlsSessionManager manager,
                                   Dictionary<string, string[]> propertyCache)
    {
        if (manager == null) return "SESSIONS|0\nSESSIONEND|";

        var sessions = manager.GetSessions();
        var builder = new StringBuilder();
        builder.Append("SESSIONS|").Append(sessions.Count);
        string selectedId = "";

        for (int i = 0; i < sessions.Count; i++)
        {
            var session = sessions[i];
            string appId = session.SourceAppUserModelId ?? "";
            var info = session.GetPlaybackInfo();
            string status = info.PlaybackStatus.ToString();

            string title, artist, album;
            string[] cached;
            if (propertyCache.TryGetValue(appId, out cached))
            {
                title = cached[0]; artist = cached[1]; album = cached[2];
            }
            else
            {
                title = artist = album = "";
            }

            // Titles change on track switches, so refresh them whenever the status changes too.
            bool stale = !propertyCache.ContainsKey(appId) || status == "Playing";
            if (stale)
            {
                try
                {
                    var props = session.TryGetMediaPropertiesAsync().AsTask().GetAwaiter().GetResult();
                    if (props != null)
                    {
                        title = props.Title ?? "";
                        artist = props.Artist ?? "";
                        album = props.AlbumTitle ?? "";
                        propertyCache[appId] = new[] { title, artist, album };
                    }
                }
                catch { }
            }

            var controls = info.Controls;
            builder.Append('\n').Append("SESSION|")
                   .Append(Esc(appId)).Append('|')
                   .Append(status).Append('|')
                   .Append(Esc(title)).Append('|')
                   .Append(Esc(artist)).Append('|')
                   .Append(Esc(album)).Append('|')
                   .Append(controls.IsPlayEnabled).Append('|')
                   .Append(controls.IsPauseEnabled).Append('|')
                   .Append(controls.IsNextEnabled).Append('|')
                   .Append(controls.IsPreviousEnabled);

            if (string.IsNullOrEmpty(selectedId) && string.Equals(appId, _selectedAppId, StringComparison.OrdinalIgnoreCase))
                selectedId = appId;
        }

        builder.Append('\n').Append("SESSIONEND|").Append(Esc(selectedId));
        return builder.ToString();
    }

    static void Apply(GlobalSystemMediaTransportControlsSession session, string command)
    {
        switch (command)
        {
            case "PLAY": session.TryPlayAsync().AsTask().GetAwaiter().GetResult(); break;
            case "PAUSE": session.TryPauseAsync().AsTask().GetAwaiter().GetResult(); break;
            case "TOGGLE":
                if (session.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                    session.TryPauseAsync().AsTask().GetAwaiter().GetResult();
                else
                    session.TryPlayAsync().AsTask().GetAwaiter().GetResult();
                break;
            case "NEXT": session.TrySkipNextAsync().AsTask().GetAwaiter().GetResult(); break;
            case "PREV": session.TrySkipPreviousAsync().AsTask().GetAwaiter().GetResult(); break;
            case "STOP": session.TryStopAsync().AsTask().GetAwaiter().GetResult(); break;
        }
    }

    static string BuildState(GlobalSystemMediaTransportControlsSession session)
    {
        if (session == null) return "STATE|||||||||";
        var info = session.GetPlaybackInfo();
        string title = "", artist = "", album = "";
        try
        {
            var props = session.TryGetMediaPropertiesAsync().AsTask().GetAwaiter().GetResult();
            if (props != null)
            {
                title = props.Title ?? "";
                artist = props.Artist ?? "";
                album = props.AlbumTitle ?? "";
            }
        }
        catch { }
        var controls = info.Controls;
        return "STATE|" + Esc(session.SourceAppUserModelId) + "|" + info.PlaybackStatus +
               "|" + Esc(title) + "|" + Esc(artist) + "|" + Esc(album) +
               "|" + controls.IsPlayEnabled + "|" + controls.IsPauseEnabled +
               "|" + controls.IsNextEnabled + "|" + controls.IsPreviousEnabled;
    }

    static string TryReadArt(GlobalSystemMediaTransportControlsSession session)
    {
        try
        {
            var props = session.TryGetMediaPropertiesAsync().AsTask().GetAwaiter().GetResult();
            if (props == null || props.Thumbnail == null) return null;
            using (var stream = props.Thumbnail.OpenReadAsync().AsTask().GetAwaiter().GetResult())
            {
                if (stream == null) return null;
                var buffer = new byte[stream.Size];
                using (var reader = new DataReader(stream))
                {
                    reader.LoadAsync((uint)stream.Size).AsTask().GetAwaiter().GetResult();
                    reader.ReadBytes(buffer);
                }
                return Convert.ToBase64String(buffer);
            }
        }
        catch { return null; }
    }

    static string Clean(string value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        return value.Replace('\n', ' ').Replace('\r', ' ').Replace('|', '/');
    }

    static string Esc(string value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        return value.Replace('|', '¦').Replace('\n', ' ').Replace('\r', ' ');
    }

    static void Emit(string line)
    {
        try
        {
            _output.WriteLine(line);
            _output.Flush();
        }
        catch { _running = false; }
    }
}
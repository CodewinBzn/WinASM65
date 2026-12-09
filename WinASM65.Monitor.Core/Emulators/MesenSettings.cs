using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace WinASM65.Monitor.Emulators
{
    /// <summary>The settings Mesen2 needs before a bridge script can open a socket.</summary>
    public static class MesenSettings
    {
        /// <summary>
        /// The ScriptTimeout the bridge needs, in seconds.
        ///
        /// While the machine is stopped at a breakpoint the bridge serves the
        /// debugger from inside the callback that stopped it: no callback fires
        /// on a stopped machine, so it is the only place commands can be read.
        /// Mesen2 ends any script that stays longer than ScriptTimeout in one
        /// callback, so the timeout is the longest a breakpoint can be looked at.
        /// 60 seconds ended debug sessions in the middle of a pause; an hour is a
        /// pause nobody runs into. Mesen2 has no command-line switch for it, so
        /// settings.json is the only place it can be set.
        /// </summary>
        public const int RequiredScriptTimeoutSeconds = 3600;

        /// <summary>
        /// Mesen2 runs every script with io, require and os disabled, and refuses to
        /// execute a script longer than ScriptTimeout seconds. Without the three
        /// settings below, a bridge cannot open a socket at all and a long pause
        /// kills the script mid-command.
        ///
        /// The file is written beside the emulator and every change is reported,
        /// never applied silently: this changes a file outside the project. Only
        /// the three settings are touched; everything else in the file is kept.
        /// A file that is not valid JSON is left alone and reported.
        /// </summary>
        public static bool Ensure(string emulatorPath, TextWriter log)
        {
            string settingsPath = Path.Combine(Path.GetDirectoryName(emulatorPath) ?? ".", "settings.json");

            JsonObject root;
            if (File.Exists(settingsPath))
            {
                try
                {
                    root = JsonNode.Parse(File.ReadAllText(settingsPath)) as JsonObject;
                }
                catch (JsonException)
                {
                    root = null;
                }

                if (root == null)
                {
                    log.WriteLine("[mesen2] " + settingsPath + " is not a valid JSON object; it was left unchanged.");
                    log.WriteLine("[mesen2] Add: \"Debug\": { \"ScriptWindow\": { \"AllowIoOsAccess\": true,"
                        + " \"AllowNetworkAccess\": true, \"ScriptTimeout\": " + RequiredScriptTimeoutSeconds + " } }");
                    return false;
                }
            }
            else
            {
                root = new JsonObject();
            }

            List<string> changes = Apply(root);
            if (changes.Count == 0)
                return true;

            try
            {
                File.WriteAllText(settingsPath, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            }
            catch (IOException ex)
            {
                log.WriteLine("[mesen2] cannot write " + settingsPath + ": " + ex.Message);
                return false;
            }
            catch (UnauthorizedAccessException ex)
            {
                log.WriteLine("[mesen2] cannot write " + settingsPath + ": " + ex.Message);
                return false;
            }

            log.WriteLine("[mesen2] updated " + settingsPath + " so the bridge can use sockets and survive a pause: "
                + string.Join(", ", changes) + ".");
            return true;
        }

        /// <summary>
        /// Brings Debug.ScriptWindow up to what the bridge needs and names each
        /// change. A ScriptTimeout already higher than required is kept.
        /// </summary>
        internal static List<string> Apply(JsonObject root)
        {
            List<string> changes = new List<string>();

            JsonObject debug = root["Debug"] as JsonObject;
            if (debug == null)
            {
                debug = new JsonObject();
                root["Debug"] = debug;
            }

            JsonObject window = debug["ScriptWindow"] as JsonObject;
            if (window == null)
            {
                window = new JsonObject();
                debug["ScriptWindow"] = window;
            }

            foreach (string key in new[] { "AllowIoOsAccess", "AllowNetworkAccess" })
            {
                JsonNode value = window[key];
                if (value == null || value.GetValueKind() != JsonValueKind.True)
                {
                    window[key] = true;
                    changes.Add(key + " = true");
                }
            }

            int seconds = 0;
            JsonNode timeout = window["ScriptTimeout"];
            if (timeout != null && timeout.GetValueKind() == JsonValueKind.Number)
                timeout.AsValue().TryGetValue(out seconds);

            if (seconds < RequiredScriptTimeoutSeconds)
            {
                window["ScriptTimeout"] = RequiredScriptTimeoutSeconds;
                changes.Add("ScriptTimeout " + (timeout == null ? "set to " : seconds + " -> ") + RequiredScriptTimeoutSeconds);
            }

            return changes;
        }
    }
}

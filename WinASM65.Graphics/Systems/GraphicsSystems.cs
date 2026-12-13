using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using WinASM65.Graphics.Assets;

namespace WinASM65.Graphics.Systems
{
    /// <summary>
    /// The machines the designer can draw for, by the id asset files name.
    ///
    /// <para>
    /// Every machine is a description file (<c>*.gfxsys.json</c>): the built-in
    /// ones are embedded in this library; <see cref="LoadDirectory"/> adds those
    /// of a folder (a project's <c>.winasm65/systems</c>, a user's own), which may
    /// replace a built-in machine by giving its id. <see cref="Register"/> takes a
    /// machine written in code, for hardware a description cannot state.
    /// </para>
    /// </summary>
    public static class GraphicsSystems
    {
        /// <summary>The extension of a description file.</summary>
        public const string Extension = ".gfxsys.json";

        private static readonly object Gate = new object();
        private static readonly Dictionary<string, IGraphicsSystem> Known = new Dictionary<string, IGraphicsSystem>(StringComparer.OrdinalIgnoreCase);
        private static readonly List<IGraphicsSystem> Ordered = new List<IGraphicsSystem>();
        private static readonly List<AssetDiagnostic> LoadDiagnostics = new List<AssetDiagnostic>();

        static GraphicsSystems()
        {
            Assembly assembly = typeof(GraphicsSystems).Assembly;
            List<string> names = new List<string>(assembly.GetManifestResourceNames());
            // The NES first: the default machine of an asset with no system.
            names.Sort((a, b) =>
            {
                bool nesA = a.StartsWith("nes.", StringComparison.OrdinalIgnoreCase);
                bool nesB = b.StartsWith("nes.", StringComparison.OrdinalIgnoreCase);
                return nesA != nesB ? (nesA ? -1 : 1) : StringComparer.Ordinal.Compare(a, b);
            });
            foreach (string name in names)
            {
                if (!name.EndsWith(Extension, StringComparison.OrdinalIgnoreCase))
                    continue;
                using (Stream stream = assembly.GetManifestResourceStream(name))
                using (StreamReader reader = new StreamReader(stream))
                    Add(reader.ReadToEnd(), "builtin:" + name);
            }
        }

        /// <summary>Every graphics system once, built-in ones first, in a stable order.</summary>
        public static IReadOnlyList<IGraphicsSystem> All
        {
            get { lock (Gate) return Ordered.ToArray(); }
        }

        /// <summary>What went wrong loading description files, built-in and added ones.</summary>
        public static IReadOnlyList<AssetDiagnostic> Diagnostics
        {
            get { lock (Gate) return LoadDiagnostics.ToArray(); }
        }

        /// <summary>The graphics system of an id or alias, or null when the designer does not know the machine.</summary>
        public static IGraphicsSystem For(string id)
        {
            if (string.IsNullOrWhiteSpace(id))
                return null;
            lock (Gate)
            {
                IGraphicsSystem system;
                return Known.TryGetValue(id.Trim(), out system) ? system : null;
            }
        }

        /// <summary>
        /// Adds every <c>*.gfxsys.json</c> of a folder, in name order. A file that
        /// does not load is reported and skipped; the others still load. Returns
        /// the diagnostics of this folder.
        /// </summary>
        public static List<AssetDiagnostic> LoadDirectory(string directory)
        {
            List<AssetDiagnostic> diagnostics = new List<AssetDiagnostic>();
            if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
                return diagnostics;
            string[] files = Directory.GetFiles(directory, "*" + Extension);
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            foreach (string file in files)
            {
                string text;
                try
                {
                    text = File.ReadAllText(file);
                }
                catch (IOException e)
                {
                    diagnostics.Add(AssetDiagnostic.Error(file, "$", e.Message));
                    continue;
                }
                diagnostics.AddRange(Add(text, file));
            }
            return diagnostics;
        }

        /// <summary>Adds the machine a description text states; its diagnostics, empty when it loaded.</summary>
        public static List<AssetDiagnostic> Add(string json, string file)
        {
            List<AssetDiagnostic> diagnostics = new List<AssetDiagnostic>();
            SystemDescription description = AssetJson.Parse<SystemDescription>(json, file, diagnostics);
            DescribedGraphicsSystem system = description == null ? null : DescribedGraphicsSystem.Create(description, file, diagnostics);
            if (system != null)
            {
                List<string> ids = new List<string> { system.Id };
                ids.AddRange(system.Aliases);
                Register(system, ids);
                foreach (DescribedGraphicsSystem variant in system.Variants())
                    Register(variant, new[] { variant.Id });
            }
            lock (Gate)
                LoadDiagnostics.AddRange(diagnostics);
            return diagnostics;
        }

        /// <summary>Adds a machine under its id and other names, replacing a machine known by any of them.</summary>
        public static void Register(IGraphicsSystem system, IEnumerable<string> ids)
        {
            List<string> names = new List<string>(ids);
            if (!names.Contains(system.Id))
                names.Add(system.Id);
            lock (Gate)
            {
                // The new machine takes the place of the first one it replaces.
                int at = -1;
                foreach (string id in names)
                {
                    IGraphicsSystem previous;
                    if (!Known.TryGetValue(id, out previous))
                        continue;
                    int index = Ordered.IndexOf(previous);
                    if (index >= 0 && (at < 0 || index < at))
                        at = index;
                }
                foreach (string id in names)
                {
                    IGraphicsSystem previous;
                    if (Known.TryGetValue(id, out previous))
                    {
                        Ordered.Remove(previous);
                        // Its other names go with it.
                        foreach (string key in new List<string>(Known.Keys))
                        {
                            if (Known[key] == previous)
                                Known.Remove(key);
                        }
                    }
                }
                foreach (string id in names)
                    Known[id] = system;
                if (at >= 0 && at <= Ordered.Count)
                    Ordered.Insert(at, system);
                else
                    Ordered.Add(system);
            }
        }
    }
}

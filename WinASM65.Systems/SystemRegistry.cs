using System;
using System.Collections.Generic;

namespace WinASM65.Systems
{
    /// <summary>
    /// Finds the definition of a machine: by the id a project or a bridge names, or
    /// by the image a build produced.
    /// </summary>
    public static class SystemRegistry
    {
        private static readonly SystemDefinition Nes = new NesSystem();
        private static readonly SystemDefinition C64 = new C64System();
        private static readonly SystemDefinition Apple2 = new Apple2System();
        private static readonly SystemDefinition Apple2e = Apple2System.Enhanced;

        // Every id of the target catalogue that has a definition of its own.
        private static readonly Dictionary<string, SystemDefinition> Known =
            new Dictionary<string, SystemDefinition>(StringComparer.OrdinalIgnoreCase)
            {
                { "nes", Nes },
                { "famicom", Nes },
                { "c64", C64 },
                { "apple2", Apple2 },
                { "apple2e", Apple2e },
            };

        // Systems without a definition yet whose programs are cartridges, started
        // by the reset vector; every other system loads a program and runs it.
        private static readonly HashSet<string> Cartridges =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "atari2600", "vcs", "lynx" };

        /// <summary>The ids that have a definition of their own (others get the generic 6502).</summary>
        public static IReadOnlyCollection<string> DefinedIds
        {
            get { return Known.Keys; }
        }

        /// <summary>
        /// The definition of a system id; the generic 6502 for one without its own;
        /// null for none, and for <c>raw</c>, the target a project that names no
        /// system gets, which says nothing about the machine.
        /// </summary>
        public static SystemDefinition For(string systemId)
        {
            if (string.IsNullOrWhiteSpace(systemId) || string.Equals(systemId.Trim(), "raw", StringComparison.OrdinalIgnoreCase))
                return null;
            SystemDefinition definition;
            string id = systemId.Trim();
            if (Known.TryGetValue(id, out definition))
                return definition;
            return new Generic6502System(id, Cartridges.Contains(id) ? BootKind.ResetVector : BootKind.LoadAndRun);
        }

        /// <summary>The machine an image's header names, or null.</summary>
        public static SystemDefinition Detect(byte[] image)
        {
            return Nes.Recognizes(image) ? Nes : null;
        }

        /// <summary>
        /// The machine of a program, from the best source available: the system the
        /// project names, then the one the bridge reports, then the image's header;
        /// the generic 6502 when none of them knows.
        /// </summary>
        public static SystemDefinition Resolve(string projectSystem, string bridgeSystem, byte[] image)
        {
            return For(projectSystem) ?? For(bridgeSystem) ?? Detect(image) ?? new Generic6502System(null);
        }
    }
}

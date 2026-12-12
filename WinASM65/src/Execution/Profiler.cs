using System.Collections.Generic;
using System.Linq;

namespace WinASM65.Execution
{
    /// <summary>
    /// What each routine cost while the processor ran: the cycles of its own
    /// instructions (exclusive), and those of everything between a JSR to it and
    /// the RTS that returns from it (inclusive). A routine is a label; an
    /// address belongs to the nearest label at or below it.
    /// </summary>
    public sealed class Profiler
    {
        private readonly List<KeyValuePair<ushort, string>> _labels;
        private readonly Dictionary<ushort, RoutineProfileEntry> _entries = new Dictionary<ushort, RoutineProfileEntry>();
        private readonly Stack<KeyValuePair<ushort, long>> _calls = new Stack<KeyValuePair<ushort, long>>();

        /// <param name="labels">The code labels, lowest address first.</param>
        public Profiler(List<KeyValuePair<ushort, string>> labels)
        {
            _labels = labels ?? new List<KeyValuePair<ushort, string>>();
        }

        /// <summary>
        /// One executed instruction: where it was, what it was, what it cost, and
        /// the cycle count before it ran.
        /// </summary>
        public void Record(Cpu6502Core cpu, ushort pc, byte opcode, long cycles, long cyclesBefore)
        {
            RoutineProfileEntry own = EntryFor(pc);
            if (own != null)
            {
                own.ExclusiveCycles += cycles;
                own.Instructions++;
            }

            if (opcode == 0x20)
            {
                // JSR: the processor is now at the callee.
                RoutineProfileEntry callee = EntryFor(cpu.PC);
                if (callee != null)
                    callee.Calls++;
                _calls.Push(new KeyValuePair<ushort, long>(cpu.PC, cyclesBefore));
            }
            else if (opcode == 0x60 && _calls.Count > 0)
            {
                // RTS: everything since the JSR, the JSR included.
                KeyValuePair<ushort, long> call = _calls.Pop();
                RoutineProfileEntry callee = EntryFor(call.Key);
                if (callee != null)
                    callee.InclusiveCycles += cpu.Cycles - call.Value;
            }
        }

        /// <summary>The routines that ran, the costliest first.</summary>
        public IEnumerable<RoutineProfileEntry> Report()
        {
            foreach (RoutineProfileEntry e in _entries.Values)
            {
                // A routine never entered by JSR (the test body, a routine reached by JMP)
                // has no call to measure: what it cost is what it ran.
                if (e.InclusiveCycles < e.ExclusiveCycles)
                    e.InclusiveCycles = e.ExclusiveCycles;
            }
            return _entries.Values.OrderByDescending(e => e.InclusiveCycles).ThenBy(e => e.Address).ToList();
        }

        private RoutineProfileEntry EntryFor(ushort address)
        {
            int index = Owner(address);
            if (index < 0)
                return null;
            KeyValuePair<ushort, string> label = _labels[index];
            RoutineProfileEntry entry;
            if (!_entries.TryGetValue(label.Key, out entry))
            {
                entry = new RoutineProfileEntry { Name = label.Value, Address = label.Key };
                _entries[label.Key] = entry;
            }
            return entry;
        }

        /// <summary>The index of the last label at or below the address, or -1.</summary>
        private int Owner(ushort address)
        {
            int low = 0, high = _labels.Count - 1, found = -1;
            while (low <= high)
            {
                int mid = (low + high) / 2;
                if (_labels[mid].Key <= address)
                {
                    found = mid;
                    low = mid + 1;
                }
                else
                {
                    high = mid - 1;
                }
            }
            return found;
        }
    }
}

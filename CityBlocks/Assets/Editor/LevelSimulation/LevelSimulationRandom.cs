using System;

namespace CityBlocks.LevelSimulation
{
    // Explicit algorithm rather than System.Random so traces survive framework upgrades.
    internal sealed class LevelSimulationRandom
    {
        internal const string Version = "xorshift32-v1";
        internal uint State { get; private set; }
        internal LevelSimulationRandom(uint seed) { State = seed == 0 ? 0x9e3779b9u : seed; }
        internal LevelSimulationRandom Clone() => new LevelSimulationRandom(State);
        internal double NextUnit()
        {
            uint value = State;
            value ^= value << 13;
            value ^= value >> 17;
            value ^= value << 5;
            State = value;
            return value / 4294967296.0;
        }
        internal static uint Derive(uint seed, int index)
        {
            unchecked
            {
                uint value = seed + 0x9e3779b9u * ((uint)index + 1u);
                value = (value ^ (value >> 16)) * 0x85ebca6bu;
                value = (value ^ (value >> 13)) * 0xc2b2ae35u;
                return value ^ (value >> 16);
            }
        }
    }
}

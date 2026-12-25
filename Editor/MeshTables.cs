using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    // Unity's dictionaries take several times as long, and a detailed avatar has hundreds of thousands of edges.

    /// <summary>Numbers places, so that vertices at the same one share a number.</summary>
    internal sealed class PlaceTable
    {
        readonly List<Vector3> places = new();
        // One more than the number of the place.
        int[] slots = new int[1024];

        internal int Count => places.Count;

        /// <summary>Every part looks through all of the corners, so only many of them are worth several parts.</summary>
        internal static int Parts(int corners) => Math.Max(1, Math.Min(16, corners / 20000));

        static int PartOf(int hash, int parts) => (int)(((uint)hash >> 24) * parts >> 8);

        /// <summary>Number many places at once. The numbers are in no particular order.</summary>
        internal static (int[] numbers, int count) Number(int length, Func<int, Vector3> place)
        {
            // Each part takes the places whose hash starts with its number, so it never meets those of another.
            int parts = Parts(length);
            var points = Scratch<Vector3>.Rent(length);
            var hashes = Scratch<int>.Rent(length);
            Parallel.For(0, length, i => hashes[i] = Hash(points[i] = place(i)));
            var numbers = new int[length];
            var counts = new int[parts + 1];
            Parallel.For(0, parts, part =>
            {
                var table = new PlaceTable();
                for (int i = 0; i < length; i++) if (PartOf(hashes[i], parts) == part) numbers[i] = table.Number(points[i], hashes[i]);
                counts[part + 1] = table.Count;
            });
            for (int part = 0; part < parts; part++) counts[part + 1] += counts[part];
            Parallel.For(0, length, i => numbers[i] += counts[PartOf(hashes[i], parts)]);
            Scratch<Vector3>.Return(points);
            Scratch<int>.Return(hashes);
            return (numbers, counts[parts]);
        }

        internal int Number(Vector3 place) => Number(place, Hash(place));

        int Number(Vector3 place, int hash)
        {
            for (int slot = hash & slots.Length - 1; ; slot = slot + 1 & slots.Length - 1)
            {
                int known = slots[slot];
                if (known != 0)
                {
                    if (places[known - 1].Equals(place)) return known - 1;
                    continue;
                }
                places.Add(place);
                slots[slot] = places.Count;
                if (places.Count * 2 > slots.Length) Grow();
                return places.Count - 1;
            }
        }

        void Grow()
        {
            slots = new int[slots.Length * 4];
            for (int i = 0; i < places.Count; i++)
            {
                int slot = Hash(places[i]) & slots.Length - 1;
                while (slots[slot] != 0) slot = slot + 1 & slots.Length - 1;
                slots[slot] = i + 1;
            }
        }

        internal static int Hash(Vector3 place)
        {
            // Adding zero makes the two zeros one.
            uint hash = (uint)BitConverter.SingleToInt32Bits(place.x + 0f) * 0x9E3779B1u;
            hash = (hash ^ hash >> 15 ^ (uint)BitConverter.SingleToInt32Bits(place.y + 0f)) * 0x85EBCA77u;
            hash = (hash ^ hash >> 13 ^ (uint)BitConverter.SingleToInt32Bits(place.z + 0f)) * 0xC2B2AE3Du;
            return (int)(hash ^ hash >> 16);
        }
    }

    /// <summary>Holds a number for directed edges between numbered places. An edge that is not there has 0.</summary>
    internal sealed class EdgeTable : IDisposable
    {
        // One more than the key, so that 0 is free.
        readonly long[] keys;
        readonly int[] values;
        readonly int mask, shift;

        /// <param name="most">More edges than this do not fit.</param>
        internal EdgeTable(int most)
        {
            int bits = 4;
            while (1L << bits < most * 3L / 2) bits++;
            keys = Scratch<long>.Rent(1 << bits);
            values = Scratch<int>.Rent(1 << bits);
            Array.Clear(keys, 0, 1 << bits);
            Array.Clear(values, 0, 1 << bits);
            mask = (1 << bits) - 1;
            shift = 64 - bits;
        }

        public void Dispose()
        {
            Scratch<long>.Return(keys);
            Scratch<int>.Return(values);
        }

        int Slot(long key)
        {
            int slot = (int)((ulong)(key * -7046029254386353131L) >> shift);
            while (keys[slot] != 0 && keys[slot] != key) slot = slot + 1 & mask;
            return slot;
        }

        static long Key(int from, int to) => ((long)from << 32 | (uint)to) + 1;

        internal int this[int from, int to]
        {
            get => values[Slot(Key(from, to))];
            set
            {
                long key = Key(from, to);
                int slot = Slot(key);
                keys[slot] = key;
                values[slot] = value;
            }
        }
    }
}

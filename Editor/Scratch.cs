using System;
using System.Buffers;

namespace Jabulba.AvatarAccessoryFitter
{
    /// <summary>Large arrays to use for a moment. Unity stops everything to clean up after a few hundred megabytes, so use them again instead.</summary>
    internal static class Scratch<T>
    {
        // The shared pool does not keep arrays as large as these.
        static ArrayPool<T> pool = Create();

        static Scratch() => Scratch.Released += () => pool = Create();

        static ArrayPool<T> Create() => ArrayPool<T>.Create(1 << 23, 4);

        /// <summary>An array with at least this length. It holds whatever was in it before.</summary>
        internal static T[] Rent(int length) => pool.Rent(length);

        internal static void Return(T[] array) => pool.Return(array);
    }

    internal static class Scratch
    {
        internal static event Action Released;

        /// <summary>Give back the memory of all arrays that are not in use.</summary>
        internal static void Release() => Released?.Invoke();
    }
}

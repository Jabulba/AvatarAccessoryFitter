using System;
using System.Threading;
using System.Threading.Tasks;

namespace Jabulba.AvatarAccessoryFitter
{
    /// <summary>
    /// Splits many short rounds over a few threads. A round can take a hundredth of a millisecond, and starting
    /// threads for each would take longer than that. So the helpers stay for all of them and wait in between.
    /// </summary>
    internal sealed class Rounds
    {
        readonly int parts;
        readonly Action<int> work;
        // Counts the parts of all rounds together. The ones below the limit may be done now.
        int next, limit, done;
        volatile bool finished;
        Exception problem;

        Rounds(int parts, Action<int> work) => (this.parts, this.work) = (parts, work);

        /// <param name="before">Runs on this thread before each round, when no part is running.</param>
        /// <param name="work">Does one part of a round, on any thread.</param>
        internal static void Run(int rounds, int parts, Action before, Action<int> work)
        {
            int helpers = Math.Min(parts, Environment.ProcessorCount / 2) - 1;
            var all = new Rounds(parts, work);
            for (int i = 0; i < helpers; i++) Task.Run(all.Help);
            try
            {
                for (int round = 1; round <= rounds; round++)
                {
                    before();
                    Volatile.Write(ref all.limit, round * parts);
                    // Helpers may come late or not at all, and then this thread does everything.
                    while (all.TakePart()) { }
                    for (int waits = 0; Volatile.Read(ref all.done) < round * parts; waits++)
                        if (waits < 1000) Thread.SpinWait(10);
                        else Thread.Yield();
                    if (all.problem != null) throw all.problem;
                }
            }
            finally { all.finished = true; }
        }

        bool TakePart()
        {
            int part = Volatile.Read(ref next);
            if (part >= Volatile.Read(ref limit)) return false;
            if (Interlocked.CompareExchange(ref next, part + 1, part) != part) return true;
            // This thread waits for every part, also for one that fails.
            try { work(part % parts); }
            catch (Exception error) { problem = error; }
            Interlocked.Increment(ref done);
            return true;
        }

        void Help()
        {
            for (int waits = 0; !finished;)
                if (TakePart()) waits = 0;
                else if (++waits < 1000) Thread.SpinWait(10);
                else Thread.Yield();
        }
    }
}

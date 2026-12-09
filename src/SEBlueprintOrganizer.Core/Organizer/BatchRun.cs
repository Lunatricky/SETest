using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>v12: a stop request for a batch (the Abort button, or Ctrl+C in the CLI). It is checked between blueprints, never inside one.</summary>
    public class BatchStop
    {
        int _stop;
        public void Request() { Interlocked.Exchange(ref _stop, 1); }
        public bool Requested { get { return Thread.VolatileRead(ref _stop) != 0; } }
    }

    public enum BatchItemState { Done, Skipped, Failed, NotStarted }

    public class BatchItem<T>
    {
        public T Item;
        public BatchItemState State;
        public string Message;
        /// <summary>The write outcome of a projection clean (null for other batches).</summary>
        public WriteOutcome Outcome;
    }

    /// <summary>v12: what a batch did: done, skipped (nothing to do, or failed and left as it was) and not started (stopped before them).</summary>
    public class BatchResult<T>
    {
        public List<BatchItem<T>> Items = new List<BatchItem<T>>();
        public bool Stopped;
        public int Done { get { return Items.Count(i => i.State == BatchItemState.Done); } }
        public int Skipped { get { return Items.Count(i => i.State == BatchItemState.Skipped || i.State == BatchItemState.Failed); } }
        public int Failed { get { return Items.Count(i => i.State == BatchItemState.Failed); } }
        public int NotStarted { get { return Items.Count(i => i.State == BatchItemState.NotStarted); } }
        public int Total { get { return Items.Count; } }

        /// <summary>"Stopped after 3 of 10: 3 done, 0 skipped, 7 not started" / "Finished: 10 done, 0 skipped, 0 not started".</summary>
        public string Summary(string verb = "done")
        {
            return (Stopped ? "Stopped after " + (Total - NotStarted) + " of " + Total : "Finished") + ": " + Done + " " + verb + ", " + Skipped + " skipped" + (Failed > 0 ? " (" + Failed + " failed)" : "") + ", " + NotStarted + " not started";
        }
    }

    public static class BatchRun
    {
        /// <summary>
        /// Runs <paramref name="step"/> for each item in order. The stop request is looked at BEFORE each item, so the item that is running always
        /// finishes (each item is snapshot-then-write, all or nothing); the items after it are "not started". An exception in one item marks it
        /// failed (it was left as it was) and the batch goes on.
        /// step returns the state of the item (Done, Skipped, Failed) and a message.
        /// </summary>
        public static BatchResult<T> Run<T>(IEnumerable<T> items, Func<T, KeyValuePair<BatchItemState, string>> step, BatchStop stop = null, Action<int, int, T> progress = null)
        {
            var list = items.ToList();
            var res = new BatchResult<T>();
            for (int i = 0; i < list.Count; i++) res.Items.Add(new BatchItem<T> { Item = list[i], State = BatchItemState.NotStarted });
            for (int i = 0; i < list.Count; i++)
            {
                if (stop != null && stop.Requested) { res.Stopped = true; break; }
                if (progress != null) progress(i + 1, list.Count, list[i]);
                TestSlowDown();
                try
                {
                    var r = step(list[i]);
                    res.Items[i].State = r.Key; res.Items[i].Message = r.Value;
                }
                catch (Exception ex)
                {
                    res.Items[i].State = BatchItemState.Failed; res.Items[i].Message = ex.Message;
                }
            }
            return res;
        }

        /// <summary>
        /// Test only: BPO_BATCH_DELAY_MS (a number of milliseconds, at most 10000) makes every blueprint of a batch take that long, so the GUI-shot
        /// checks can catch the Abort button while a batch runs. Not set in normal use.
        /// </summary>
        public static void TestSlowDown()
        {
            int ms;
            var v = Environment.GetEnvironmentVariable("BPO_BATCH_DELAY_MS");
            if (!string.IsNullOrEmpty(v) && int.TryParse(v, out ms) && ms > 0) Thread.Sleep(Math.Min(ms, 10000));
        }
    }


    /// <summary>v12: Ctrl+C during a CLI batch asks the batch to stop after the current blueprint (instead of killing the process mid-write).</summary>
    public static class CliStop
    {
        /// <summary>A stop flag that Ctrl+C sets. Dispose the result to remove the handler.</summary>
        public static IDisposable Watch(BatchStop stop)
        {
            ConsoleCancelEventHandler h = (o, e) =>
            {
                e.Cancel = true;   // do not kill the process: the current blueprint finishes
                if (!stop.Requested) { stop.Request(); try { Console.Error.WriteLine(); Console.Error.WriteLine("Stopping after the current blueprint finishes…"); } catch { } }
            };
            Console.CancelKeyPress += h;
            return new Unhook(h);
        }

        sealed class Unhook : IDisposable
        {
            readonly ConsoleCancelEventHandler _h;
            public Unhook(ConsoleCancelEventHandler h) { _h = h; }
            public void Dispose() { Console.CancelKeyPress -= _h; }
        }
    }
}

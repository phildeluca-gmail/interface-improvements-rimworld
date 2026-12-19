using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;
using Logger = InterfaceChanges.Utility.Logger;

namespace InterfaceChanges.Drop
{
    // The "Return Books" order, ii-architecture.md section 46. Built 2026-12-12.
    //
    // Per pawn carrying a Verse.Book: TryDrop the book at the pawn's feet, then
    // queue a haul job - a bookcase first (Q194.1-A default), otherwise the
    // vanilla best-storage job. Queue order follows Pawn_JobTracker.TryTakeOrderedJob:
    // the first call per pawn passes requestQueueing false, later calls true.
    //
    // GizmoGridDrawer runs every selected pawn's action on one click, so Queue
    // is called once per pawn; calls in the same UI frame share one ORDER id.
    [StaticConstructorOnStartup]
    public static class ReturnBooks
    {
        public static readonly Texture2D Icon = ContentFinder<Texture2D>.Get("UI/ReturnBooks", false) ?? BaseContent.BadTex;

        private static readonly string launchStamp = DateTime.Now.ToString("HHmm");
        private static int orderCounter;
        private const int GiveUpTicks = 15000; // 6 in-game hours

        // One press: ORDER id shared by every pawn's call in the same frame.
        private static int pressFrame = -1;
        private static string pressId;
        // Selection counts cached per frame: the gizmo is built once per selected pawn per GetGizmos call.
        private static int countFrame = -1;
        private static int cachedSel, cachedCarrying, cachedBooks;

        private class PendingBook
        {
            public Thing book;
            public string label;
            public Job job;
            public JobDef def;
            // JobMaker pools finished jobs and reuses them; loadID is reset on reuse, so it identifies this job.
            public int jobId;
            public string destination;
        }

        private class PendingOrder
        {
            public string id;
            public int startTick;
            public List<PendingBook> books = new List<PendingBook>();
        }

        private static readonly Dictionary<Pawn, PendingOrder> pending = new Dictionary<Pawn, PendingOrder>();

        // Books held in a pawn's inventory (snapshot).
        public static List<Book> CarriedBooks(Pawn pawn)
        {
            var result = new List<Book>();
            if (pawn?.inventory?.innerContainer == null)
            {
                return result;
            }
            foreach (Thing t in pawn.inventory.innerContainer)
            {
                if (t is Book b)
                {
                    result.Add(b);
                }
            }
            return result;
        }

        // Counts over the current selection, for the gizmo's grey-out and tooltip.
        public static void CountSelection(out int pawnsSelected, out int pawnsCarrying, out int booksTotal)
        {
            if (countFrame == Time.frameCount)
            {
                pawnsSelected = cachedSel;
                pawnsCarrying = cachedCarrying;
                booksTotal = cachedBooks;
                return;
            }
            pawnsSelected = 0;
            pawnsCarrying = 0;
            booksTotal = 0;
            foreach (Pawn p in Find.Selector.SelectedPawns)
            {
                if (!p.IsColonist || p.Dead)
                {
                    continue;
                }
                pawnsSelected++;
                int n = CarriedBooks(p).Count;
                if (n > 0)
                {
                    pawnsCarrying++;
                    booksTotal += n;
                }
            }
            countFrame = Time.frameCount;
            cachedSel = pawnsSelected;
            cachedCarrying = pawnsCarrying;
            cachedBooks = booksTotal;
        }

        public static void Queue(Pawn pawn)
        {
            if (pawn?.jobs == null || pawn.Map == null || !pawn.Spawned)
            {
                return;
            }

            int frame = Time.frameCount;
            if (frame != pressFrame)
            {
                pressFrame = frame;
                pressId = "IC-" + launchStamp + "-RB" + (++orderCounter);
                countFrame = -1;
                CountSelection(out int sel, out int carrying, out int books);
                Logger.Info("ORDER " + pressId + " issued: Return Books pressed - " + sel + " pawn(s) selected, " + carrying + " carrying, " + books + " book(s) in total");
            }

            List<Book> carried = CarriedBooks(pawn);
            if (carried.Count == 0)
            {
                Logger.Info("ORDER " + pressId + ": " + pawn.LabelShort + " carries no book, skipped");
                return;
            }

            // Vanilla refuses orders to these pawns; a haul given to a downed one is a red "tried to path while downed" error.
            if (pawn.Downed || pawn.InMentalState)
            {
                Logger.Info("ORDER " + pressId + ": " + pawn.LabelShort + (pawn.Downed ? " is downed" : " is in a mental state") + ", skipped");
                return;
            }

            if (pending.TryGetValue(pawn, out PendingOrder previous))
            {
                Logger.Info("ORDER " + previous.id + " ended (replaced by new order " + pressId + "): " + pawn.LabelShort + " return books");
                LogEnd(pawn, previous, "replaced");
                pending.Remove(pawn);
            }

            var order = new PendingOrder { id = pressId, startTick = Find.TickManager.TicksGame };
            bool firstJob = true;
            bool startedLogged = false;

            foreach (Book book in carried)
            {
                string label = book.LabelShortCap;

                // Drop at the pawn's feet; Near finds the closest free cell.
                if (!pawn.inventory.innerContainer.TryDrop(book, ThingPlaceMode.Near, out Thing dropped) || dropped == null || !dropped.Spawned)
                {
                    Logger.Info("ORDER " + order.id + ": " + pawn.LabelShort + " - " + label + " could not be dropped, left in inventory");
                    continue;
                }

                if (dropped.IsForbidden(pawn))
                {
                    dropped.SetForbidden(false, false);
                }

                string destination;
                Job job = MakeHaulJob(pawn, dropped, out destination);
                if (job == null)
                {
                    if (StoreUtility.IsInAnyStorage(dropped))
                    {
                        Logger.Info("ORDER " + order.id + ": " + pawn.LabelShort + " - " + label + " dropped at " + dropped.Position + ", already in storage there, no haul needed");
                        continue;
                    }
                    Logger.Info("ORDER " + order.id + ": " + pawn.LabelShort + " - " + label + " dropped at " + dropped.Position + ", no storage accepted it, left on the ground");
                    continue;
                }

                // Read before the call: the first job starts inside it, and one that fails at once is cleared back into JobMaker's pool.
                JobDef jobDef = job.def;
                int jobId = job.loadID;
                if (pawn.jobs.TryTakeOrderedJob(job, JobTag.Misc, requestQueueing: !firstJob))
                {
                    firstJob = false;
                    order.books.Add(new PendingBook { book = dropped, label = label, job = job, def = jobDef, jobId = jobId, destination = destination });
                    Logger.Info("ORDER " + order.id + ": " + pawn.LabelShort + " - " + label + " dropped at " + dropped.Position + ", haul to " + destination + " queued");
                    if (!startedLogged)
                    {
                        startedLogged = true;
                        Logger.Info("ORDER " + order.id + " started: " + pawn.LabelShort + " " + jobDef.defName + " " + dropped);
                    }
                }
                else
                {
                    Logger.Info("ORDER " + order.id + ": " + pawn.LabelShort + " - " + label + " dropped at " + dropped.Position + ", haul job to " + destination + " refused by the job tracker, left on the ground");
                }
            }

            if (order.books.Count == 0)
            {
                Logger.Info("ORDER " + order.id + " ended (failed to start: no haul job queued): " + pawn.LabelShort + " return books");
            }
            else
            {
                pending[pawn] = order;
            }
        }

        // Bookcase first (nearest that accepts, can be reserved and reached);
        // otherwise vanilla's HaulToStorageJob, which ranks all storage by priority then distance.
        private static Job MakeHaulJob(Pawn pawn, Thing book, out string destination)
        {
            Building_Bookcase best = null;
            float bestDist = float.MaxValue;
            foreach (Building_Bookcase shelf in pawn.Map.listerBuildings.AllBuildingsColonistOfClass<Building_Bookcase>())
            {
                // Space counts hauls other pawns already have on the way, so a forced haul does not cancel theirs.
                if (shelf.IsForbidden(pawn) || !shelf.Accepts(book) || shelf.GetSpaceRemainingWithEnroute(book.def, null) <= 0)
                {
                    continue;
                }
                if (!pawn.CanReserveAndReach(shelf, PathEndMode.Touch, Danger.Deadly))
                {
                    continue;
                }
                float dist = (shelf.Position - pawn.Position).LengthHorizontalSquared;
                if (dist < bestDist)
                {
                    bestDist = dist;
                    best = shelf;
                }
            }

            if (best != null)
            {
                Job job = JobMaker.MakeJob(JobDefOf.HaulToContainer, book, best);
                job.count = 1;
                job.haulMode = HaulMode.ToContainer;
                destination = "bookcase " + best.LabelCap + " at " + best.Position;
                return job;
            }

            destination = "none";
            try
            {
                Job job = HaulAIUtility.HaulToStorageJob(pawn, book);
                if (job != null)
                {
                    destination = job.def.defName + " " + job.targetB;
                }
                return job;
            }
            catch (Exception ex)
            {
                Logger.Info("Return Books: HaulToStorageJob threw " + ex.GetType().Name + " for " + book.LabelShortCap + ": " + ex.Message);
                return null;
            }
        }

        // Called every 60 ticks from HotkeyComponent. An order ends when none
        // of its haul jobs is current or queued, or after GiveUpTicks.
        public static void PollOrders()
        {
            if (pending.Count == 0)
            {
                return;
            }

            int now = Find.TickManager.TicksGame;
            var done = new List<Pawn>();
            foreach (KeyValuePair<Pawn, PendingOrder> pair in pending)
            {
                Pawn pawn = pair.Key;
                PendingOrder order = pair.Value;
                string reason = null;
                if (pawn == null || pawn.Destroyed || pawn.Dead)
                {
                    reason = "pawn dead or gone";
                }
                else if (pawn.Downed)
                {
                    reason = "pawn downed";
                }
                else
                {
                    bool any = false;
                    foreach (PendingBook pb in order.books)
                    {
                        if (pb.job != null && StillQueued(pawn, pb.job, pb.def, pb.jobId))
                        {
                            any = true;
                        }
                        else
                        {
                            pb.job = null;
                        }
                    }
                    if (!any)
                    {
                        reason = "every queued haul job has run or been replaced";
                    }
                    else if (now - order.startTick > GiveUpTicks)
                    {
                        reason = "gave up after " + (now - order.startTick) + " ticks with haul job(s) still queued";
                    }
                }

                if (reason != null)
                {
                    Logger.Info("ORDER " + order.id + " ended (" + reason + "): " + pawn?.LabelShort + " return books");
                    LogEnd(pawn, order, reason);
                    done.Add(pawn);
                }
            }

            foreach (Pawn pawn in done)
            {
                pending.Remove(pawn);
            }
        }

        // Per-book outcome, read when the order ends. Never lets a read failure escape.
        private static void LogEnd(Pawn pawn, PendingOrder order, string reason)
        {
            try
            {
                var parts = new List<string>();
                foreach (PendingBook pb in order.books)
                {
                    parts.Add(pb.label + ": " + Outcome(pb));
                }
                Logger.Info("ORDER " + order.id + " end state: " + pawn?.LabelShort + " | " + string.Join(" | ", parts.ToArray()));
            }
            catch (Exception ex)
            {
                Logger.Info("ORDER " + order.id + " end state: could not be read (" + ex.GetType().Name + ")");
            }
        }

        private static string Outcome(PendingBook pb)
        {
            Thing b = pb.book;
            if (b == null || b.Destroyed)
            {
                return "target gone (destroyed)";
            }
            if (b.Spawned)
            {
                return StoreUtility.IsInAnyStorage(b)
                    ? "stored in storage at " + b.Position
                    : "not stored - on the ground at " + b.Position + " (interrupted or haul failed; wanted " + pb.destination + ")";
            }
            if (b.ParentHolder is Building_Bookcase shelf)
            {
                return "stored in " + shelf.LabelCap + " at " + shelf.Position;
            }
            if (b.ParentHolder is Pawn_CarryTracker)
            {
                return "still being carried (interrupted)";
            }
            return "held by " + (b.ParentHolder?.ToString() ?? "nothing");
        }

        private static bool StillQueued(Pawn pawn, Job job, JobDef def, int jobId)
        {
            if (pawn.jobs == null || job.def != def || job.loadID != jobId)
            {
                return false;
            }
            if (pawn.jobs.curJob == job)
            {
                return true;
            }
            return pawn.jobs.jobQueue != null && pawn.jobs.jobQueue.Contains(job);
        }

        public static void EndAllForLoad()
        {
            foreach (KeyValuePair<Pawn, PendingOrder> pair in pending)
            {
                Logger.Info("ORDER " + pair.Value.id + " ended (game loaded): " + pair.Key?.LabelShort + " return books");
            }
            pending.Clear();
            pressFrame = -1;
        }
    }
}

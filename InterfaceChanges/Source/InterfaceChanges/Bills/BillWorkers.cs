using System.Collections.Generic;
using System.Linq;
using InterfaceChanges.Utility;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace InterfaceChanges.Bills
{
    // "Clear workers" (ii-architecture.md section 53). Sets every bill of the selected
    // benches to Any worker and clears the bill's link to a started item.
    //
    // Verified in Assembly-CSharp 2026-12-19: the name in a bill's status line is
    // Bill_ProductionWithUft.BoundWorker, the maker (Creator) of the item the bill is
    // bound to, and a bound bill is skipped for every other pawn (WorkGiver_DoBill).
    // SetBoundUft(null) clears both ends of the link, the state vanilla itself leaves when
    // a maker is downed. The item, its maker, ingredients and workLeft are not touched:
    // its maker takes it up again from any bill of the recipe (ClosestUnfinishedThingForBill).
    public static class BillWorkers
    {
        public static bool NamesWorker(Bill bill)
        {
            if (bill.PawnRestriction != null || bill.SlavesOnly || bill.MechsOnly || bill.NonMechsOnly) return true;
            var uft = bill as Bill_ProductionWithUft;
            return uft != null && uft.BoundUft != null;
        }

        public static bool AnyToClear(IEnumerable<Thing> benches)
        {
            foreach (Thing t in benches)
            {
                IBillGiver giver = t as IBillGiver;
                if (giver == null || giver.BillStack == null) continue;
                foreach (Bill b in giver.BillStack.Bills) if (NamesWorker(b)) return true;
            }
            return false;
        }

        // One answer per frame: every selected bench asks for the same selection.
        private static int anyFrame = -1;
        private static bool anyResult;

        public static bool AnyToClearInSelection()
        {
            if (anyFrame != Time.frameCount)
            {
                anyFrame = Time.frameCount;
                anyResult = AnyToClear(Find.Selector.SelectedObjects.OfType<Building>()
                    .Where(b => b.Faction == Faction.OfPlayer).Cast<Thing>());
            }
            return anyResult;
        }

        // The pawn working on the item now (its maker, or one sent to finish it), or null.
        private static Pawn WorkingOn(UnfinishedThing uft, Map map)
        {
            if (Touches(uft.Creator, uft)) return uft.Creator;
            List<ReservationManager.Reservation> res = map.reservationManager.ReservationsReadOnly;
            for (int i = 0; i < res.Count; i++)
            {
                if (res[i].Target.Thing == uft && Touches(res[i].Claimant, uft)) return res[i].Claimant;
            }
            return null;
        }

        private static bool Touches(Pawn pawn, UnfinishedThing uft)
        {
            Job job = pawn == null ? null : pawn.CurJob;
            if (job == null) return false;
            return job.targetB.Thing == uft || (job.targetQueueB != null && job.targetQueueB.Exists(t => t.Thing == uft));
        }

        public static void ClearAll(List<Thing> benches)
        {
            int billsCleared = 0, unlinked = 0;
            var left = new List<string>();
            var done = new List<string>();
            Thing look = benches.Count > 0 ? benches[0] : null;

            foreach (Thing bench in benches)
            {
                IBillGiver giver = bench as IBillGiver;
                if (giver == null || giver.BillStack == null || bench.Map == null) continue;
                foreach (Bill bill in giver.BillStack.Bills.ToList())
                {
                    string was = bill.PawnRestriction != null ? bill.PawnRestriction.LabelShort
                        : bill.SlavesOnly ? "slaves only" : bill.MechsOnly ? "mechs only" : bill.NonMechsOnly ? "non-mechs only" : null;
                    if (was != null)
                    {
                        bill.SetAnyPawnRestriction();
                        billsCleared++;
                        done.Add("bill " + bill.Label + " at " + bench.LabelShort + ": worker " + was + " -> Any worker");
                    }

                    var ub = bill as Bill_ProductionWithUft;
                    UnfinishedThing uft = ub == null ? null : ub.BoundUft;
                    if (uft == null) continue;
                    string maker = uft.Creator == null ? "its maker" : uft.Creator.LabelShort;
                    Pawn worker = WorkingOn(uft, bench.Map);
                    if (worker != null)
                    {
                        left.Add(bill.LabelCap + " at " + bench.LabelShort + " (" + worker.LabelShort + " is working on it now)");
                        continue;
                    }
                    ub.SetBoundUft(null);
                    unlinked++;
                    done.Add("bill " + bill.Label + " at " + bench.LabelShort
                        + " [" + (bench.Map.Parent == null ? "map " + bench.Map.Index : bench.Map.Parent.LabelCap.ToString()) + "]: name " + maker
                        + " cleared; " + uft.LabelNoCount + " (" + uft.ThingID + ", " + uft.workLeft.ToString("F0") + " work left) kept at " + uft.PositionHeld + ", maker still " + maker);
                }
            }

            string msg = "Clear workers: " + billsCleared + " bill" + (billsCleared == 1 ? "" : "s") + " set to Any worker, "
                + unlinked + " bill" + (unlinked == 1 ? "" : "s") + " freed from a started item" + (unlinked == 0 ? "" : " (items kept)")
                + (left.Count == 0 ? "." : "; name kept: " + string.Join("; ", left.ToArray()) + ".");
            Utility.Logger.Report(msg, look);
            foreach (string line in done) Utility.Logger.Info("Clear workers: " + line);
        }
    }

    // Beside "Copy all bills". Several selected benches merge their identical buttons;
    // as for Paste bills, one click is turned into one action over the whole group.
    public class Command_ClearWorkers : Command_Action
    {
        private static Texture2D icon0;
        private readonly Thing thing;

        public Command_ClearWorkers(Thing thing, bool anyToClear)
        {
            this.thing = thing;
            defaultLabel = "Clear workers";
            defaultDesc = "Set every bill of the selected benches to Any worker and remove the name of the pawn who started an item. The started item and its work are kept; anyone may start the bill.";
            if (icon0 == null) icon0 = ContentFinder<Texture2D>.Get("UI/IIClearWorkers", false) ?? BaseContent.BadTex;
            icon = icon0;
            alsoClickIfOtherInGroupClicked = false;
            action = () => { };
            if (!anyToClear) Disable("no bill names a worker");
        }

        public override void ProcessGroupInput(Event ev, List<Gizmo> group)
        {
            var targets = new List<Thing> { thing };
            foreach (Gizmo g in group)
            {
                var other = g as Command_ClearWorkers;
                if (other != null && !targets.Contains(other.thing)) targets.Add(other.thing);
            }
            Utility.Logger.Info("Clear workers pressed on " + string.Join(", ", targets.Select(t => t.LabelShortCap).ToArray()) + " (" + targets.Count + " benches).");
            BillWorkers.ClearAll(targets);
        }
    }
}

using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using Verse;
using Logger = InterfaceChanges.Utility.Logger;

namespace InterfaceChanges.Patches
{
    // Postfix on RimWorld.Building_Bed.GetFloatMenuOptions(Pawn myPawn): adds
    // "Assign <pawn> as owner" to the right-click menu of a bed. Vanilla calls
    // this only for one selected, order-taking humanlike pawn, so several
    // selected pawns or none get nothing (ii-architecture.md section 28.5;
    // the no-selection case was answered "take no action", no hook exists).
    // Offered only when the bed has a free slot, so nobody is ever bumped.
    // When CanAssignTo refuses or the ideology forbids, the option is shown
    // greyed with the reason in the label.
    [HarmonyPatch(typeof(Building_Bed), nameof(Building_Bed.GetFloatMenuOptions))]
    public static class BedAssignMenuPatch
    {
        public static IEnumerable<FloatMenuOption> Postfix(IEnumerable<FloatMenuOption> __result, Building_Bed __instance, Pawn myPawn)
        {
            foreach (FloatMenuOption vanilla in __result)
            {
                yield return vanilla;
            }
            FloatMenuOption extra = null;
            try
            {
                extra = BuildOption(__instance, myPawn);
            }
            catch (System.Exception ex)
            {
                Logger.Warning("BedAssignMenuPatch: could not build the option: " + ex.Message);
            }
            if (extra != null)
            {
                yield return extra;
            }
        }

        private static FloatMenuOption BuildOption(Building_Bed bed, Pawn pawn)
        {
            if (!Core.InterfaceChangesMod.Settings.assignOwnerFromMenu || pawn == null)
            {
                return null;
            }
            // one selected pawn only (Q68.4)
            if (Find.Selector.NumSelected != 1 || Find.Selector.SingleSelectedThing != pawn)
            {
                return null;
            }
            CompAssignableToPawn comp = bed.CompAssignableToPawn;
            // vanilla's own Assign-gizmo gate: player's, not prison, not medical
            // and not an animal bed: CanAssignTo accepts a colonist there, vanilla's window lists only animals
            if (comp == null || bed.Faction != Faction.OfPlayer || bed.ForPrisoners || bed.Medical || !bed.def.building.bed_humanlike)
            {
                return null;
            }
            if (bed.IsOwner(pawn) || !comp.HasFreeSlot)
            {
                return null;
            }
            string label = "Assign " + pawn.LabelShort + " as owner";
            AcceptanceReport can = comp.CanAssignTo(pawn);
            if (!can.Accepted)
            {
                string reason = string.IsNullOrEmpty(can.Reason) ? "cannot be assigned" : can.Reason;
                return new FloatMenuOption(label + " (" + reason + ")", null);
            }
            if (!Find.IdeoManager.classicMode && comp.IdeoligionForbids(pawn))
            {
                return new FloatMenuOption(label + " (ideology forbids)", null);
            }
            return new FloatMenuOption(label, () => Assign(bed, comp, pawn));
        }

        // The click is the event; logged start, end and who (if anyone) lost a bed.
        private static void Assign(Building_Bed bed, CompAssignableToPawn comp, Pawn pawn)
        {
            string bedLabel = bed.LabelCap;
            List<Pawn> before = new List<Pawn>(comp.AssignedPawnsForReading);
            Building_Bed previous = pawn.ownership?.OwnedBed;
            Logger.Info("ASSIGN BED start: " + pawn.LabelShort + " -> " + bedLabel + " at " + bed.Position + " on " + bed.Map
                + " (owners before: " + Names(before) + ", pawn's previous bed: " + (previous != null ? previous.LabelCap : "none") + ")");
            // the game can run while the menu is open; a slot taken meanwhile must not bump its owner (Q68.1)
            if (!bed.Spawned || !comp.HasFreeSlot)
            {
                Logger.Info("ASSIGN BED end: unchanged, " + (bed.Spawned ? "the free slot was taken while the menu was open" : "the bed is gone"));
                return;
            }
            comp.TryAssignPawn(pawn);
            List<Pawn> after = new List<Pawn>(comp.AssignedPawnsForReading);
            if (after.Contains(pawn))
            {
                Logger.Info("ASSIGN BED end: " + pawn.LabelShort + " is now an owner (owners: " + Names(after) + ")");
            }
            else
            {
                Logger.Info("ASSIGN BED end: unchanged, owners " + Names(after));
            }
            foreach (Pawn lost in before.Where(p => !after.Contains(p)))
            {
                Logger.Info("ASSIGN BED bumped: " + lost.LabelShort + " lost " + bedLabel);
            }
        }

        private static string Names(List<Pawn> pawns)
        {
            return pawns.Count == 0 ? "none" : string.Join(", ", pawns.Select(p => p.LabelShort).ToArray());
        }
    }
}

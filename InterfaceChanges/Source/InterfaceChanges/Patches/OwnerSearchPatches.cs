using System.Collections.Generic;
using HarmonyLib;
using InterfaceChanges.Core;
using InterfaceChanges.Search;
using RimWorld;
using UnityEngine;
using Verse;

namespace InterfaceChanges.Patches
{
    // Prefix on Dialog_AssignBuildingOwner.DoWindowContents: draws the box
    // first, so its keyboard focus holds (architecture 6.9), and moves the
    // list down under it.
    [HarmonyPatch(typeof(Dialog_AssignBuildingOwner), nameof(Dialog_AssignBuildingOwner.DoWindowContents))]
    public static class OwnerSearchWindowPatch
    {
        public static void Prefix(Dialog_AssignBuildingOwner __instance, ref Rect inRect, ref Vector2 ___scrollPosition)
        {
            if (!InterfaceChangesMod.Settings.ownerSearchEnabled) return;
            if (__instance != OwnerSearch.Current) OwnerSearch.Open(__instance);

            var box = new Rect(inRect.x, inRect.y, Mathf.Min(240f, inRect.width), QuickSearchWidget.WidgetHeight);
            string before = OwnerSearch.Widget.filter.Text;
            OwnerSearch.Widget.OnGUI(box);
            // back to the top, or the matches can sit above the view
            if (OwnerSearch.Widget.filter.Text != before) ___scrollPosition = Vector2.zero;
            if (OwnerSearch.FocusPending && Event.current.type == EventType.Repaint)
            {
                OwnerSearch.Widget.Focus();
                OwnerSearch.FocusPending = false;
            }
            inRect.yMin += QuickSearchWidget.WidgetHeight + 4f;
        }
    }

    // Postfix on the window's private SortTmpList, which fills the list it
    // draws from: once with the owners, once with the candidates. Owners stay
    // visible (Q69.5).
    [HarmonyPatch(typeof(Dialog_AssignBuildingOwner), "SortTmpList")]
    public static class OwnerSearchSortPatch
    {
        public static void Postfix(Dialog_AssignBuildingOwner __instance, IEnumerable<Pawn> collection,
            CompAssignableToPawn ___assignable, List<Pawn> ___tmpPawnSorted)
        {
            if (!InterfaceChangesMod.Settings.ownerSearchEnabled || __instance != OwnerSearch.Current) return;
            if (ReferenceEquals(collection, ___assignable.AssignedPawnsForReading)) return;
            if (!OwnerSearch.Widget.filter.Active)
            {
                OwnerSearch.Widget.noResultsMatched = false;
                return;
            }

            var owners = ___assignable.AssignedPawnsForReading;
            int candidates = 0;
            foreach (Pawn p in ___tmpPawnSorted) if (!owners.Contains(p)) candidates++;
            ___tmpPawnSorted.RemoveAll(p => !OwnerSearch.Matches(p));
            int kept = 0;
            foreach (Pawn p in ___tmpPawnSorted) if (!owners.Contains(p)) kept++;
            OwnerSearch.Widget.noResultsMatched = kept == 0;
            OwnerSearch.Note(___assignable.parent.LabelCap, kept, candidates);
        }
    }
}

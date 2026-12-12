using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using InterfaceChanges.Dialogs;
using Logger = InterfaceChanges.Utility.Logger;

namespace InterfaceChanges.Patches
{
    // The two patches behind the worker list window, ii-architecture.md
    // section 45. Both are postfixes applied by hand so a missing target is
    // logged instead of thrown.
    public static class WorkerListPatches
    {
        private static FieldInfo billField;

        public static void Apply(Harmony harmony)
        {
            // 45.1 Postfix on FloatMenuMakerMap.TryMakeFloatMenu_NonPawn: with a
            // bench selected, vanilla offers nothing for the bench's own cell,
            // so this opens the worker list when the click lands on the bench.
            MethodInfo nonPawn = AccessTools.DeclaredMethod(typeof(FloatMenuMakerMap), "TryMakeFloatMenu_NonPawn");
            if (nonPawn == null)
            {
                Logger.Warning("WorkerListPatches: FloatMenuMakerMap.TryMakeFloatMenu_NonPawn not found, the bench right-click will not open the worker list.");
            }
            else
            {
                harmony.Patch(nonPawn, postfix: new HarmonyMethod(typeof(WorkerListPatches), nameof(BenchClickPostfix)));
                Logger.Info("WorkerListPatches applied to FloatMenuMakerMap.TryMakeFloatMenu_NonPawn.");
            }

            // 45.2 Postfix on Dialog_BillConfig.GeneratePawnRestrictionOptions:
            // adds a "Worker list window..." entry to the bill's Worker dropdown.
            billField = AccessTools.Field(typeof(Dialog_BillConfig), "bill");
            MethodInfo options = AccessTools.DeclaredMethod(typeof(Dialog_BillConfig), "GeneratePawnRestrictionOptions");
            if (options == null || billField == null)
            {
                Logger.Warning("WorkerListPatches: Dialog_BillConfig.GeneratePawnRestrictionOptions or its bill field not found, the bill Worker dropdown is unchanged.");
            }
            else
            {
                harmony.Patch(options, postfix: new HarmonyMethod(typeof(WorkerListPatches), nameof(BillOptionsPostfix)));
                Logger.Info("WorkerListPatches applied to Dialog_BillConfig.GeneratePawnRestrictionOptions.");
            }
        }

        public static void BenchClickPostfix(Thing selectedThing)
        {
            try
            {
                // Buildings only: Corpse is also an IBillGiver and must not
                // answer a right-click with a "no bill" message.
                if (!(selectedThing is Building) || !(selectedThing is IBillGiver))
                {
                    return;
                }
                // Another thing in the clicked cell gave vanilla a menu; do
                // not stack the window on top of it.
                if (Find.WindowStack.WindowOfType<FloatMenu>() != null)
                {
                    return;
                }
                Map map = selectedThing.Map;
                if (map == null || map != Find.CurrentMap)
                {
                    return;
                }
                IntVec3 cell = IntVec3.FromVector3(UI.MouseMapPosition());
                if (!cell.InBounds(map) || !selectedThing.OccupiedRect().Contains(cell))
                {
                    return;
                }
                Dialog_WorkerList.OpenForBench(selectedThing);
            }
            catch (Exception ex)
            {
                Logger.Warning("Worker list: bench right-click failed: " + ex);
            }
        }

        public static void BillOptionsPostfix(Dialog_BillConfig __instance, ref IEnumerable<Widgets.DropdownMenuElement<Pawn>> __result)
        {
            try
            {
                Bill_Production bill = billField.GetValue(__instance) as Bill_Production;
                if (bill != null)
                {
                    __result = Prepend(bill, __result);
                }
            }
            catch (Exception ex)
            {
                Logger.Warning("Worker list: adding the dropdown entry failed: " + ex);
            }
        }

        private static IEnumerable<Widgets.DropdownMenuElement<Pawn>> Prepend(Bill_Production bill, IEnumerable<Widgets.DropdownMenuElement<Pawn>> original)
        {
            yield return new Widgets.DropdownMenuElement<Pawn>
            {
                option = new FloatMenuOption("Worker list window...", delegate { Dialog_WorkerList.OpenForBill(bill); }),
                payload = null
            };
            foreach (Widgets.DropdownMenuElement<Pawn> element in original)
            {
                yield return element;
            }
        }
    }
}

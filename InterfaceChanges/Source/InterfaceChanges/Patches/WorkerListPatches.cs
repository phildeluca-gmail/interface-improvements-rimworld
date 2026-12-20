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
    // The patches behind the worker list window, ii-architecture.md section 45,
    // applied by hand so a missing target is logged instead of thrown. No
    // transpiler.
    public static class WorkerListPatches
    {
        private static FieldInfo billField;
        private static MethodInfo generator;
        private static bool bypass;
        private static bool declinedLogged;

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

            // 45.2 Prefix on Dialog_BillConfig.GeneratePawnRestrictionOptions: a
            // click on the bill's Worker dropdown opens the worker list window in
            // place of vanilla's float menu.
            billField = AccessTools.Field(typeof(Dialog_BillConfig), "bill");
            generator = AccessTools.DeclaredMethod(typeof(Dialog_BillConfig), "GeneratePawnRestrictionOptions");
            if (generator == null || billField == null)
            {
                Logger.Warning("WorkerListPatches: Dialog_BillConfig.GeneratePawnRestrictionOptions, or its bill field not found, the bill Worker dropdown is unchanged.");
            }
            else
            {
                harmony.Patch(generator, prefix: new HarmonyMethod(typeof(WorkerListPatches), nameof(GeneratorPrefix)));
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

        // Vanilla's Worker dropdown (Widgets.Dropdown) calls the generator once, at
        // the click, lists it into a FloatMenu and adds that to the window stack.
        // While the bill dialog is being drawn this opens the window instead and
        // returns one stand-in option that closes its own menu without drawing, so
        // the 190 pawn entries are never built. Any failure: vanilla runs.
        public static bool GeneratorPrefix(Dialog_BillConfig __instance, ref IEnumerable<Widgets.DropdownMenuElement<Pawn>> __result)
        {
            if (bypass)
            {
                return true;
            }
            try
            {
                Bill_Production bill = billField.GetValue(__instance) as Bill_Production;
                if (bill == null)
                {
                    return true;
                }
                if (Find.WindowStack.currentlyDrawnWindow != __instance)
                {
                    if (!declinedLogged)
                    {
                        declinedLogged = true;
                        Logger.Info("Worker list: the worker options were asked for from outside the bill dialog's drawing code; vanilla list kept (logged once).");
                    }
                    return true;
                }
                if (!Dialog_WorkerList.OpenForBill(bill, VanillaGroupOptions(__instance)))
                {
                    Logger.Warning("Worker list: window did not open, vanilla Worker list shown.");
                    return true;
                }
                __result = new List<Widgets.DropdownMenuElement<Pawn>>
                {
                    new Widgets.DropdownMenuElement<Pawn> { option = new SelfClosingOption(), payload = null }
                };
                return false;
            }
            catch (Exception ex)
            {
                Logger.Warning("Worker list: opening from the Worker button failed, vanilla list shown: " + ex);
                return true;
            }
        }

        // The vanilla entries that set a kind of worker rather than one pawn
        // (Any worker, Any slave, Any mech, Any non-mech, Any mechanitor), with
        // vanilla's own actions. The generator is lazy and lists these first, so
        // reading stops at the first pawn entry and the rest are never built.
        private static List<FloatMenuOption> VanillaGroupOptions(Dialog_BillConfig dialog)
        {
            var result = new List<FloatMenuOption>();
            bypass = true;
            try
            {
                var options = (IEnumerable<Widgets.DropdownMenuElement<Pawn>>)generator.Invoke(dialog, null);
                foreach (Widgets.DropdownMenuElement<Pawn> element in options)
                {
                    if (element.payload != null)
                    {
                        break;
                    }
                    result.Add(element.option);
                }
            }
            finally
            {
                bypass = false;
            }
            return result;
        }

        // FloatMenu.DoWindowContents calls DoGUI on its options each GUI event and
        // draws nothing else (no background, no shadow), so the menu is gone at its
        // first event with nothing shown and no close sound.
        private class SelfClosingOption : FloatMenuOption
        {
            public SelfClosingOption() : base("Worker list window", null)
            {
            }

            public override bool DoGUI(Rect rect, bool colonistOrdering, FloatMenu floatMenu)
            {
                Find.WindowStack.TryRemove(floatMenu, false);
                return false;
            }
        }
    }
}

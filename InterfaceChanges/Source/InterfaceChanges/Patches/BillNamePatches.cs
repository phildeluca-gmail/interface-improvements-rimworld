using System.Reflection;
using HarmonyLib;
using InterfaceChanges.Naming;
using RimWorld;
using UnityEngine;
using Verse;
using Logger = InterfaceChanges.Utility.Logger;

namespace InterfaceChanges.Patches
{
    // Three postfixes (ii-architecture.md section 57, Q226.7-A, 8-A and 13),
    // applied by hand so a missing target is logged.
    //  - Bill.Clone: a copy keeps the name. Every override (production, medical,
    //    with unfinished item) starts from this one.
    //  - Bill.LabelCap getter: a named bill reads "Name (make parka)". The game
    //    draws the bill list row, the settings title and "bill complete" from it.
    //  - Dialog_BillConfig.DoWindowContents: the rename button.
    public static class BillNamePatches
    {
        public static void Apply(Harmony harmony)
        {
            MethodInfo clone = AccessTools.DeclaredMethod(typeof(Bill), "Clone");
            if (clone == null)
            {
                Logger.Warning("BillNamePatches: Bill.Clone not found, copied bills will lose their names.");
            }
            else
            {
                harmony.Patch(clone, postfix: new HarmonyMethod(typeof(BillNamePatches), nameof(ClonePostfix)));
                Logger.Info("BillNamePatches applied to Bill.Clone.");
            }

            MethodInfo label = AccessTools.DeclaredPropertyGetter(typeof(Bill), "LabelCap");
            if (label == null)
            {
                Logger.Warning("BillNamePatches: Bill.LabelCap not found, bill names will not be shown.");
                return;
            }
            harmony.Patch(label, postfix: new HarmonyMethod(typeof(BillNamePatches), nameof(LabelPostfix)));

            MethodInfo window = AccessTools.DeclaredMethod(typeof(Dialog_BillConfig), "DoWindowContents");
            if (window == null)
            {
                Logger.Warning("BillNamePatches: Dialog_BillConfig.DoWindowContents not found, bills cannot be renamed.");
                return;
            }
            harmony.Patch(window, postfix: new HarmonyMethod(typeof(BillNamePatches), nameof(WindowPostfix)));
            Logger.Info("BillNamePatches applied to Bill.LabelCap and Dialog_BillConfig.DoWindowContents.");
        }

        public static void ClonePostfix(Bill __instance, Bill __result)
        {
            Names.Copied(__instance, __result);
        }

        public static void LabelPostfix(Bill __instance, ref string __result)
        {
            string name = Names.Of(__instance);
            if (name.Length > 0)
            {
                __result = name + " (" + __instance.Label + ")";
            }
        }

        // The title is drawn at x 40, 400 wide; the button sits just past it.
        public static void WindowPostfix(Bill_Production ___bill)
        {
            if (!Names.CanName(___bill))
            {
                return;
            }
            Rect button = new Rect(448f, 2f, 30f, 30f);
            TooltipHandler.TipRegion(button, "Name this bill. An empty name brings back the game's.");
            if (Widgets.ButtonImage(button, TexButton.Rename))
            {
                Find.WindowStack.Add(new Dialog_RenameNamed(new BillNameTarget(___bill)));
            }
        }
    }
}

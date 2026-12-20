using System;
using HarmonyLib;
using InterfaceChanges.Bindings;
using Verse;
using Logger = InterfaceChanges.Utility.Logger;

namespace InterfaceChanges.Patches
{
    // Postfix on Verse.ReverseDesignatorDatabase.InitDesignators (private): the
    // game builds the list of reverse designators (the buttons Strip, Finish
    // off and the like that appear on a selected thing) here, and Allow Tool
    // adds its own in a postfix on the same method. Priority.Last runs ours after
    // theirs, so Finish off is in the list. ii-architecture.md section 52.
    // These designators are separate objects from the ones in the architect
    // Orders panel, so the Orders panel is not touched.
    [HarmonyPatch(typeof(ReverseDesignatorDatabase), "InitDesignators")]
    public static class ReverseButtonKeysPatch
    {
        [HarmonyPriority(Priority.Last)]
        public static void Postfix(ReverseDesignatorDatabase __instance)
        {
            try
            {
                ReverseButtonKeys.Apply(__instance.AllDesignators);
            }
            catch (Exception ex)
            {
                Logger.Warning("Selected-thing button keys not applied: " + ex);
            }
        }
    }
}

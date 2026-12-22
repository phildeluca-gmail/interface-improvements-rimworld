using HarmonyLib;
using InterfaceChanges.Core;
using RimWorld;
using Verse;
using Logger = InterfaceChanges.Utility.Logger;

namespace InterfaceChanges.Patches
{
    // Adds the time left to the solar flare line of the right-hand condition
    // list: "Solar flare (5 hrs 12 mins)". Patches GameCondition.get_LabelCap
    // (postfix), but only while GameConditionManager.DoConditionsUI or
    // TotalHeightAt is running (flag set by a prefix, restored by a finalizer),
    // so letters, logs and the tooltip keep the plain label. TotalHeightAt is
    // included because it sizes the list from the same text. Permanent flares
    // get no countdown. See ii-architecture.md section 54.
    public static class SolarFlareCountdownPatch
    {
        private static bool drawing;

        public static void Apply(Harmony harmony)
        {
            var label = AccessTools.PropertyGetter(typeof(GameCondition), nameof(GameCondition.LabelCap));
            var ui = AccessTools.Method(typeof(GameConditionManager), nameof(GameConditionManager.DoConditionsUI));
            var height = AccessTools.Method(typeof(GameConditionManager), nameof(GameConditionManager.TotalHeightAt));
            if (label == null || ui == null || height == null)
            {
                Logger.Warning("SolarFlareCountdownPatch: LabelCap, DoConditionsUI or TotalHeightAt not found, no flare countdown.");
                return;
            }
            var pre = new HarmonyMethod(typeof(SolarFlareCountdownPatch), nameof(Prefix));
            var fin = new HarmonyMethod(typeof(SolarFlareCountdownPatch), nameof(Finalizer));
            harmony.Patch(ui, prefix: pre, finalizer: fin);
            harmony.Patch(height, prefix: pre, finalizer: fin);
            harmony.Patch(label, postfix: new HarmonyMethod(typeof(SolarFlareCountdownPatch), nameof(Postfix)));
            Logger.Info("SolarFlareCountdownPatch applied to GameCondition.LabelCap (while GameConditionManager.DoConditionsUI and TotalHeightAt run).");
        }

        public static void Prefix(out bool __state)
        {
            // Restored, not cleared, at the end: the map's manager calls its parent's.
            __state = drawing;
            drawing = true;
        }

        public static void Finalizer(bool __state)
        {
            drawing = __state;
        }

        public static void Postfix(GameCondition __instance, ref string __result)
        {
            if (!drawing || __instance.def == null || __instance.def.defName != "SolarFlare" || __instance.Permanent)
            {
                return;
            }
            if (!InterfaceChangesMod.Settings.solarFlareCountdown)
            {
                return;
            }
            __result = __result + " (" + __instance.TicksLeft.ToStringTicksToPeriod(false, true) + ")";
        }
    }
}

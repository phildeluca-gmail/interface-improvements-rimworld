using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Logger = InterfaceChanges.Utility.Logger;

namespace InterfaceChanges.Patches
{
    // Prefix (never skips) on the private RimWorld.ColonistBarColonistDrawer.DrawIcons(Rect rect, Pawn colonist),
    // which DrawColonist calls once per entry, after the portrait and before the name. A prefix there,
    // not a postfix on DrawColonist, so the mental-state and other icons are drawn over the box.
    // Applied by hand so a missing target is logged instead of throwing out of PatchAll.
    // ii-architecture.md section 49.
    public static class HealthBoxesPatch
    {
        private static bool warned;

        // Deferred: DrawIcons reads the drawer class's static textures, and compiling it in order to
        // patch it can load them. Mod constructors run on the loading thread, where ContentFinder
        // returns null, which would leave the whole bar without icons. ExecuteWhenFinished runs on
        // the main thread, after the mods' textures are loaded.
        public static void Apply(Harmony harmony)
        {
            LongEventHandler.ExecuteWhenFinished(delegate { ApplyNow(harmony); });
        }

        private static void ApplyNow(Harmony harmony)
        {
            MethodInfo target = AccessTools.DeclaredMethod(typeof(ColonistBarColonistDrawer), "DrawIcons", new[] { typeof(Rect), typeof(Pawn) });
            if (target == null)
            {
                Logger.Warning("HealthBoxesPatch: ColonistBarColonistDrawer.DrawIcons not found, the colonist bar health boxes will not be drawn.");
                return;
            }
            harmony.Patch(target, prefix: new HarmonyMethod(typeof(HealthBoxesPatch), nameof(Prefix)));
            Logger.Info("HealthBoxesPatch applied to ColonistBarColonistDrawer.DrawIcons.");
        }

        public static void Prefix(Rect rect, Pawn colonist)
        {
            try
            {
                Health.HealthBoxes.DrawBox(rect, colonist);
            }
            catch (System.Exception e)
            {
                if (!warned)
                {
                    warned = true;
                    Logger.Warning("Health box drawing threw " + e.GetType().Name + " (logged once): " + e.Message);
                }
            }
        }
    }
}

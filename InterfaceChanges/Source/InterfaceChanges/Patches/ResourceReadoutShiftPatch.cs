using System.Reflection;
using HarmonyLib;
using InterfaceChanges.Core;
using RimWorld;
using UnityEngine;
using Verse;
using Logger = InterfaceChanges.Utility.Logger;

namespace InterfaceChanges.Patches
{
    // Prefix and finalizer on RimWorld.ResourceReadout.ResourceReadoutOnGUI(),
    // the one method that draws the top-left resource list (it calls
    // DoReadoutSimple / DoReadoutCategorized; verified by reflection on
    // lib\Assembly-CSharp.dll). The prefix puts a translate-right matrix on
    // GUI.matrix, so everything the readout draws moves 10 px right. The
    // matrix also transforms Event.current.mousePosition inside the call, so
    // hover, click and scroll hit-tests move with the drawing. The finalizer
    // (runs even if the original throws) restores the old matrix. No
    // transpiler. See ii-architecture.md section 23.
    public static class ResourceReadoutShiftPatch
    {
        private const float ShiftX = 10f;

        // ii-architecture.md section 31: the colour of the colonist bar's group
        // frame (ColonistBarColonistDrawer.DrawGroupFrame, current map).
        internal static readonly Color BoxColor = new Color(0.5f, 0.5f, 0.5f, 0.4f);
        private static AccessTools.FieldRef<ResourceReadout, float> drawnHeight;
        private static bool boxLogged;

        public static void Apply(Harmony harmony)
        {
            MethodInfo target = AccessTools.DeclaredMethod(typeof(ResourceReadout), "ResourceReadoutOnGUI");
            if (target == null)
            {
                Logger.Warning("ResourceReadoutShiftPatch: ResourceReadout.ResourceReadoutOnGUI not found, resource list will not be moved.");
                return;
            }

            try
            {
                drawnHeight = AccessTools.FieldRefAccess<ResourceReadout, float>("lastDrawnHeight");
            }
            catch (System.Exception ex)
            {
                Logger.Warning("ResourceReadoutShiftPatch: ResourceReadout.lastDrawnHeight not found, no grey box. " + ex.Message);
            }

            harmony.Patch(target,
                prefix: new HarmonyMethod(AccessTools.Method(typeof(ResourceReadoutShiftPatch), nameof(Prefix))),
                finalizer: new HarmonyMethod(AccessTools.Method(typeof(ResourceReadoutShiftPatch), nameof(Finalizer))));
            Logger.Info("ResourceReadoutShiftPatch applied to ResourceReadout.ResourceReadoutOnGUI (" + ShiftX + " px right).");
        }

        // __state carries the matrix to restore
        public static void Prefix(ResourceReadout __instance, out Matrix4x4 __state)
        {
            __state = GUI.matrix;
            GUI.matrix = __state * Matrix4x4.Translate(new Vector3(ShiftX, 0f, 0f));
            DrawBox(__instance);
        }

        // One box for the whole list, drawn before it so the text is on top.
        // The height is what the list drew last frame.
        private static void DrawBox(ResourceReadout readout)
        {
            if (drawnHeight == null || !InterfaceChangesMod.Settings.drawTextBackgrounds
                || Event.current.type != EventType.Repaint || Current.ProgramState != ProgramState.Playing
                || Find.MainTabsRoot.OpenTab == MainButtonDefOf.Menu)
            {
                return;
            }

            // The same two rects ResourceReadoutOnGUI uses.
            Rect rect = Prefs.ResourceReadoutCategorized
                ? new Rect(2f, 7f, 124f, UI.screenHeight - 7 - 200f)
                : new Rect(7f, 7f, 110f, UI.screenHeight - 7 - 200f);
            rect.height = Mathf.Min(drawnHeight(readout), rect.height);
            if (rect.height <= 0f)
            {
                return;
            }

            Widgets.DrawRectFast(rect, BoxColor);
            if (!boxLogged)
            {
                boxLogged = true;
                Logger.Info("BACKGROUND applied: resources");
            }
        }

        public static void Finalizer(Matrix4x4 __state)
        {
            GUI.matrix = __state;
        }
    }
}

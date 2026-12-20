using System.Reflection;
using HarmonyLib;
using InterfaceChanges.Boarding;
using Verse;
using Logger = InterfaceChanges.Utility.Logger;

namespace InterfaceChanges.Patches
{
    // Postfix on GetInspectString of Vehicle Framework's VehiclePawn, which
    // fills the lower-left info box: puts "On the way / Aboard / Waiting"
    // lines above the vehicle's own text, because the pane shows only four to
    // five lines before it scrolls. The method is resolved by reflection on
    // Vehicles.VehiclePawn and patched where it is declared - in the 1.5
    // build that is Verse.Pawn, which VehiclePawn does not override, so the
    // postfix checks the instance is a vehicle and returns at once for any
    // other pawn. Applied by hand; with no Vehicle Framework nothing is patched.
    // Safe in the mod constructor: every mod's assemblies are loaded before
    // the first one runs, and the method reads no static texture (its only
    // static reads are Pawn's own lists and a DebugSettings flag).
    // See ii-architecture.md section 51.
    public static class BoardingStatusPatch
    {
        public static void Apply(Harmony harmony)
        {
            if (!VehicleBoarding.Active)
            {
                return;
            }
            MethodInfo target = AccessTools.Method(VehicleBoarding.VehicleType, "GetInspectString", new System.Type[0]);
            if (target == null)
            {
                Logger.Warning("BoardingStatusPatch: VehiclePawn.GetInspectString not found, boarding status will not be drawn.");
                return;
            }
            // An inherited method found through VehiclePawn still has VehiclePawn
            // as its reflected type, and Harmony refuses to patch that. Ask the
            // declaring type for it instead.
            target = AccessTools.DeclaredMethod(target.DeclaringType, "GetInspectString", new System.Type[0]);
            harmony.Patch(target, postfix: new HarmonyMethod(typeof(BoardingStatusPatch), nameof(Postfix)));
            Logger.Info("BoardingStatusPatch applied to " + target.DeclaringType.FullName + ".GetInspectString.");
        }

        public static void Postfix(Pawn __instance, ref string __result)
        {
            if (!VehicleBoarding.IsVehicle(__instance))
            {
                return;
            }
            string extra = VehicleBoarding.StatusText(__instance);
            if (extra.NullOrEmpty())
            {
                return;
            }
            __result = __result.NullOrEmpty() ? extra : extra + "\n" + __result;
        }
    }
}

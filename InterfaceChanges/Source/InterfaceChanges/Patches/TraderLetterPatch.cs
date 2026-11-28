using HarmonyLib;
using RimWorld;
using Verse;
using Logger = InterfaceChanges.Utility.Logger;

namespace InterfaceChanges.Patches
{
    // Prefix and postfix on RimWorld.IncidentWorker_OrbitalTraderArrival.TryExecuteWorker (protected,
    // declared on this exact class). Vanilla (verified by decompiling) builds a TradeShip, sends the
    // "trade ship passing nearby" letter through SendStandardLetter only when a comms console that is
    // powered (or has no power comp) exists, sets tradeShip.WasAnnounced to match, then calls
    // map.passingShipManager.AddShip, which appends to passingShips. LetterStack.ReceiveLetter adds the
    // letter to LetterStack.letters and Find.Archive as the same object, and ChoiceLetter builds its
    // dialog from the stored text when opened, so editing Text shows in both the letter and History.
    // The prefix records the ship and letter counts so the postfix only touches what this call added.
    // Applied by hand so a missing target is logged. ii-architecture.md section 36.
    public static class TraderLetterPatch
    {
        private const string CallingPrefix = "\n\nCalling: ";

        public struct Counts
        {
            public int Ships;
            public int Letters;
        }

        public static void Apply(Harmony harmony)
        {
            var target = AccessTools.DeclaredMethod(typeof(IncidentWorker_OrbitalTraderArrival), "TryExecuteWorker", new[] { typeof(IncidentParms) });
            if (target == null)
            {
                Logger.Warning("TraderLetterPatch: IncidentWorker_OrbitalTraderArrival.TryExecuteWorker not found, trader letters will not name the settlement.");
                return;
            }
            harmony.Patch(target,
                prefix: new HarmonyMethod(AccessTools.Method(typeof(TraderLetterPatch), nameof(Prefix))),
                postfix: new HarmonyMethod(AccessTools.Method(typeof(TraderLetterPatch), nameof(Postfix))));
            Logger.Info("TraderLetterPatch applied to IncidentWorker_OrbitalTraderArrival.TryExecuteWorker.");
        }

        public static void Prefix(IncidentParms parms, out Counts __state)
        {
            Map map = parms?.target as Map;
            __state.Ships = map?.passingShipManager?.passingShips?.Count ?? -1;
            __state.Letters = Find.LetterStack?.LettersListForReading?.Count ?? -1;
        }

        public static void Postfix(bool __result, IncidentParms parms, Counts __state)
        {
            if (!__result || __state.Ships < 0 || __state.Letters < 0) return;
            Map map = parms?.target as Map;
            var ships = map?.passingShipManager?.passingShips;
            if (ships == null || ships.Count <= __state.Ships)
            {
                Logger.Warning("Trader letter: the incident fired but added no passing ship, letter not edited.");
                return;
            }
            var tradeShip = ships[__state.Ships] as TradeShip;
            if (tradeShip == null)
            {
                Logger.Warning("Trader letter: the ship added by the incident is not a trade ship, letter not edited.");
                return;
            }
            string shipName = tradeShip.name;
            if (!tradeShip.WasAnnounced)
            {
                Logger.Info("Trader letter: ship " + shipName + " arrived unannounced (no powered comms console), no letter to edit.");
                return;
            }

            var letters = Find.LetterStack.LettersListForReading;
            ChoiceLetter letter = null;
            for (int i = letters.Count - 1; i >= __state.Letters && i >= 0; i--)
            {
                var candidate = letters[i] as ChoiceLetter;
                if (candidate != null && !string.IsNullOrEmpty(shipName) && candidate.Text.RawText != null && candidate.Text.RawText.Contains(shipName))
                {
                    letter = candidate;
                    break;
                }
            }
            if (letter == null)
            {
                // Announced but no letter arrived, e.g. parms.silent or parms.sendLetter false.
                Logger.Info("Trader letter: ship " + shipName + " was announced but no new letter names it, letter not edited.");
                return;
            }
            string settlement = map.Parent?.Label;
            if (string.IsNullOrEmpty(settlement))
            {
                Logger.Warning("Trader letter: ship " + shipName + " has a letter but the map has no parent settlement, letter not edited.");
                return;
            }
            if (letter.Text.RawText.Contains(CallingPrefix))
            {
                Logger.Info("Trader letter: ship " + shipName + " letter already names a settlement, not edited again.");
                return;
            }
            letter.Text = letter.Text + CallingPrefix + settlement;
            Logger.Info("Trader letter: ship " + shipName + " now names settlement " + settlement + ".");
        }
    }
}

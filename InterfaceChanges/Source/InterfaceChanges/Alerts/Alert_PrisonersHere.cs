using System.Collections.Generic;
using System.Linq;
using System.Text;
using HarmonyLib;
using InterfaceChanges.Core;
using RimWorld;
using Verse;
using Logger = InterfaceChanges.Utility.Logger;

namespace InterfaceChanges.Alerts
{
    // ii-architecture.md section 30. One line in the right-edge alert stack,
    // "3 Prisoners here <settlement>", for the map on screen only. Vanilla's
    // Alert.OnClick does the click-through; AlertsReadout finds Alert
    // subclasses by reflection, so no patch.
    public class Alert_PrisonersHere : Alert
    {
        private const int ScanInterval = 250;

        private readonly List<Pawn> culprits = new List<Pawn>();
        // The list as last logged, with the names.
        private readonly Dictionary<Pawn, string> previous = new Dictionary<Pawn, string>();
        private int lastScanTick;
        private Map scannedMap;
        private Game scannedGame;

        public Alert_PrisonersHere()
        {
            // Same priority as Be Lazy's "Bed problems".
            defaultPriority = AlertPriority.Medium;
        }

        public override string GetLabel()
        {
            string place = scannedMap?.Parent != null ? scannedMap.Parent.LabelCap.ToString() : "this map";
            return culprits.Count + (culprits.Count == 1 ? " Prisoner here " : " Prisoners here ") + place;
        }

        public override TaggedString GetExplanation()
        {
            var sb = new StringBuilder("Prisoners on this map:\n");
            foreach (Pawn p in culprits)
            {
                sb.Append("\n  ").Append(p.LabelShortCap);
            }
            return sb.ToString();
        }

        public override AlertReport GetReport()
        {
            if (Current.ProgramState != ProgramState.Playing || Find.TickManager == null) return AlertReport.Inactive;

            if (!InterfaceChangesMod.Settings.prisonersAlertEnabled)
            {
                End("disabled");
                return AlertReport.Inactive;
            }

            Map map = Find.CurrentMap;
            if (map == null)
            {
                End("no map on screen");
                return AlertReport.Inactive;
            }

            int now = Find.TickManager.TicksGame;
            if (scannedGame != Current.Game || map != scannedMap || now < lastScanTick || now - lastScanTick >= ScanInterval)
            {
                if (scannedGame != Current.Game) End("another game loaded");
                else if (map != scannedMap) End("map changed");
                scannedGame = Current.Game;
                scannedMap = map;
                lastScanTick = now;
                culprits.Clear();
                foreach (Pawn p in map.mapPawns.PrisonersOfColonySpawned)
                {
                    if (p.IsPrisonerOfColony) culprits.Add(p);
                }
                LogChange();
            }
            else if (culprits.RemoveAll(p => !p.Spawned || p.Map != map || p.Dead || !p.IsPrisonerOfColony) > 0)
            {
                // Between scans, and while paused.
                LogChange();
            }

            return culprits.Count > 0 ? AlertReport.CulpritsAre(culprits) : AlertReport.Inactive;
        }

        protected override void OnClick()
        {
            bool right = UnityEngine.Event.current != null && UnityEngine.Event.current.button == 1;
            base.OnClick();
            int index = AccessTools.FieldRefAccess<Alert, int>("jumpToTargetCycleIndex")(this);
            var selected = Find.Selector.SingleSelectedThing;
            Logger.Info("ALERT Prisoners here clicked (" + (right ? "right" : "left") + "): " + culprits.Count
                + " prisoners, index " + index + ", selected " + (selected != null ? selected.LabelShort : "none"));
        }

        private void LogChange()
        {
            var joined = culprits.Where(p => !previous.ContainsKey(p)).Select(p => p.LabelShort).ToArray();
            var left = previous.Where(kv => !culprits.Contains(kv.Key)).Select(kv => kv.Value + " (" + WhyLeft(kv.Key) + ")").ToArray();
            if (joined.Length == 0 && left.Length == 0) return;

            if (previous.Count == 0)
                Logger.Info("ALERT Prisoners here start: " + culprits.Count + " on " + scannedMap + " (" + GetLabel() + "): " + string.Join(", ", joined));
            else if (culprits.Count == 0)
                Logger.Info("ALERT Prisoners here end: " + string.Join(", ", left));
            else
                Logger.Info("ALERT Prisoners here changed: " + previous.Count + " -> " + culprits.Count
                    + ", joined " + string.Join(", ", joined) + ", left " + string.Join(", ", left));

            previous.Clear();
            foreach (Pawn p in culprits) previous[p] = p.LabelShort;
        }

        private void End(string why)
        {
            if (previous.Count > 0) Logger.Info("ALERT Prisoners here end: " + why);
            previous.Clear();
            culprits.Clear();
            scannedMap = null;
        }

        private string WhyLeft(Pawn p)
        {
            if (p.Dead) return "died";
            if (!p.IsPrisonerOfColony) return "recruited or released";
            return "left";
        }
    }
}

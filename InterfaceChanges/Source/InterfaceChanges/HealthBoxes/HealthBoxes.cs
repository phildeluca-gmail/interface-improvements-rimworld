using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;
using InterfaceChanges.Core;
using Logger = InterfaceChanges.Utility.Logger;

namespace InterfaceChanges.Health
{
    // ii-architecture.md section 49. A coloured box inside a colonist bar entry: red for a
    // missing part or organ (not fingers, toes or noses), yellow for a replacement part at the
    // tech level of vanilla's simple prosthetics or lower and not better than natural. One box only, red beats yellow.
    // Old scars and healed injuries are ignored: only added parts and missing-part hediffs count.
    // Drawn by HealthBoxesPatch (prefix on ColonistBarColonistDrawer.DrawIcons); the draw
    // call reads the per-pawn cache, the hediff scan runs on a slow interval.
    public static class HealthBoxes
    {
        private const int RefreshTicks = 250;
        private const int SeenWindowFrames = 300;
        private const float LogIntervalSeconds = 10f;
        private const int MaxCached = 1000;

        private static readonly Color Yellow = new Color(1f, 0.85f, 0.1f, 1f);
        private static readonly Color Red = new Color(0.9f, 0.1f, 0.1f, 1f);

        private struct Entry
        {
            public bool yellow;
            public bool red;
            public int hediffCount;
            public int nextRefreshTick;
            public int seenFrame;
        }

        private static readonly Dictionary<int, Entry> cache = new Dictionary<int, Entry>();
        private static readonly Dictionary<HediffDef, bool> lowTechByDef = new Dictionary<HediffDef, bool>();
        private static TechLevel simpleProstheticLevel = TechLevel.Undefined;
        private static BodyPartDef finger, toe, nose;
        private static bool defsResolved;

        private static bool countsDirty;
        private static float lastLogTime = -1f;
        private static int lastLoggedYellow = -1, lastLoggedRed = -1, lastLoggedPawns = -1;

        // ---- the switch ---------------------------------------------------

        public static bool Enabled
        {
            get { return InterfaceChangesMod.Settings != null && InterfaceChangesMod.Settings.showHealthBoxes; }
        }

        // Icon in the bottom-right play-settings row and checkbox in Mod options share this.
        public static void SetShown(bool on, string source)
        {
            if (InterfaceChangesMod.Settings.showHealthBoxes == on) return;
            InterfaceChangesMod.Settings.showHealthBoxes = on;
            InterfaceChangesMod.SaveSettings();
            Logger.Info("Colonist bar health boxes switched " + (on ? "on" : "off") + " (" + source + ").");
            if (on) ResetCache();
        }

        // Called from the Mod options checkbox, which has already changed the field.
        public static void NoteCheckboxChanged(bool now)
        {
            Logger.Info("Colonist bar health boxes switched " + (now ? "on" : "off") + " (Mod options).");
            if (now) ResetCache();
        }

        // Also called when a game is loaded or started: pawn ids repeat between saves.
        // No Unity calls here, a game loads on a worker thread.
        public static void ResetCache()
        {
            cache.Clear();
            countsDirty = false;
            lastLoggedYellow = lastLoggedRed = lastLoggedPawns = -1;
            lastLogTime = -1f;
        }

        // ---- draw ---------------------------------------------------------

        // rect is the entry's portrait box as DrawColonist received it, so it already carries
        // the bar scale and the larger-group scale. Runs after the portrait and before the
        // activity icons (mental state, sleeping, slave) and the name, so those stay on top.
        // GUI.color at this point is white at 0.8 of the entry's fade (message overlap, other
        // map or caravan, being dragged), so the box takes its fade from there.
        public static void DrawBox(Rect rect, Pawn colonist)
        {
            if (!Enabled || colonist == null || colonist.Dead || colonist.health?.hediffSet == null) return;
            if (Event.current.type != EventType.Repaint) return;

            Entry e = Get(colonist);
            if (!e.red && !e.yellow) return;

            Color old = GUI.color;
            Color c = e.red ? Red : Yellow;
            c.a = Mathf.Min(1f, old.a / 0.8f);
            GUI.color = c;
            // Inside the white highlight line, which is 2 or 3 px thick by the same test.
            Widgets.DrawBox(rect.ContractedBy(rect.width <= 22f ? 2 : 3), 2);
            GUI.color = old;
        }

        private static Entry Get(Pawn pawn)
        {
            int id = pawn.thingIDNumber;
            int tick = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            int count = pawn.health.hediffSet.hediffs.Count;
            Entry e;
            if (cache.TryGetValue(id, out e) && e.hediffCount == count && tick < e.nextRefreshTick && tick >= e.nextRefreshTick - RefreshTicks - 60)
            {
                e.seenFrame = Time.frameCount;
                cache[id] = e;
                return e;
            }
            bool wasYellow = e.yellow, wasRed = e.red;
            bool had = cache.ContainsKey(id);
            // Pawns that died or left are never looked up again; drop them all now and then.
            if (!had && cache.Count >= MaxCached) cache.Clear();
            Entry fresh = Compute(pawn);
            fresh.hediffCount = count;
            // Spread refreshes so 190 pawns do not all rescan on one frame.
            fresh.nextRefreshTick = tick + RefreshTicks + (id % 50);
            fresh.seenFrame = Time.frameCount;
            cache[id] = fresh;
            if (!had || wasYellow != fresh.yellow || wasRed != fresh.red) countsDirty = true;
            MaybeLogSummary();
            return fresh;
        }

        // ---- the scan (slow path, never from the draw call directly each frame) ---

        private static Entry Compute(Pawn pawn)
        {
            ResolveDefs();
            Entry e = new Entry();
            HediffSet set = pawn.health.hediffSet;

            // Red: top-level missing parts. Vanilla's own cached list skips a missing child of
            // a missing parent (counted once) and everything under a replaced part.
            List<Hediff_MissingPart> missing = set.GetMissingPartsCommonAncestors();
            for (int i = 0; i < missing.Count; i++)
            {
                BodyPartDef d = missing[i].Part?.def;
                if (d == null) continue;
                if (d == finger || d == toe || d == nose) continue;
                e.red = true;
                break;
            }

            // Yellow: only worth looking when not already red (red wins).
            if (!e.red)
            {
                List<Hediff> all = set.hediffs;
                for (int i = 0; i < all.Count; i++)
                {
                    if (all[i] is Hediff_AddedPart && IsLowTech(all[i].def))
                    {
                        e.yellow = true;
                        break;
                    }
                }
            }
            return e;
        }

        private static void ResolveDefs()
        {
            if (defsResolved) return;
            defsResolved = true;
            finger = DefDatabase<BodyPartDef>.GetNamedSilentFail("Finger");
            toe = DefDatabase<BodyPartDef>.GetNamedSilentFail("Toe");
            nose = DefDatabase<BodyPartDef>.GetNamedSilentFail("Nose");
            ThingDef simple = DefDatabase<ThingDef>.GetNamedSilentFail("SimpleProstheticLeg");
            simpleProstheticLevel = simple != null && simple.techLevel != TechLevel.Undefined ? simple.techLevel : TechLevel.Industrial;
            Logger.Info("Health boxes: yellow is a replacement part at tech level " + simpleProstheticLevel
                + " or lower; fingers, toes and noses are not counted as missing (Finger " + (finger != null) + ", Toe " + (toe != null) + ", Nose " + (nose != null) + ").");
        }

        // The tech level of an installed part is the tech level of the item given back when
        // it is removed (HediffDef.spawnThingOnRemoved). A part marked better than natural is
        // never yellow (Q203.9-B: the power claw gets no box). Without an item (vanilla's
        // denture) or with an item whose level is unset, the part is yellow unless it is
        // better than natural or its efficiency is above 1. Decided once per def, logged once per def.
        private static bool IsLowTech(HediffDef def)
        {
            bool result;
            if (lowTechByDef.TryGetValue(def, out result)) return result;

            ThingDef item = def.spawnThingOnRemoved;
            string why;
            if (def.addedPartProps != null && def.addedPartProps.betterThanNatural)
            {
                result = false;
                why = "better than natural";
            }
            else if (item != null && item.techLevel != TechLevel.Undefined)
            {
                result = item.techLevel <= simpleProstheticLevel;
                why = "item " + item.defName + " is " + item.techLevel;
            }
            else
            {
                AddedBodyPartProps props = def.addedPartProps;
                bool better = props != null && props.partEfficiency > 1f;
                result = !better;
                why = (item == null ? "no item on removal" : "item " + item.defName + " has no tech level")
                    + (better ? ", efficiency above 1" : ", not better than natural");
            }
            lowTechByDef[def] = result;
            Logger.Info("Health boxes: " + def.defName + " is " + (result ? "yellow" : "not yellow") + " (" + why + ").");
            return result;
        }

        // ---- log ------------------------------------------------------------

        // One line with the counts, only when they changed, at most every ten seconds.
        private static void MaybeLogSummary()
        {
            if (!countsDirty) return;
            // First pawn after a reset starts the wait, so the first line counts the whole bar.
            if (lastLogTime < 0f) lastLogTime = Time.realtimeSinceStartup;
            if (Time.realtimeSinceStartup - lastLogTime < LogIntervalSeconds) return;
            countsDirty = false;
            lastLogTime = Time.realtimeSinceStartup;
            int y = 0, r = 0, n = 0;
            foreach (KeyValuePair<int, Entry> kv in cache)
            {
                if (Time.frameCount - kv.Value.seenFrame > SeenWindowFrames) continue;
                n++;
                if (kv.Value.red) r++;
                else if (kv.Value.yellow) y++;
            }
            if (y == lastLoggedYellow && r == lastLoggedRed && n == lastLoggedPawns) return;
            lastLoggedYellow = y;
            lastLoggedRed = r;
            lastLoggedPawns = n;
            Logger.Info("Health boxes: " + n + " bar pawns, " + r + " red, " + y + " yellow.");
        }

        // ---- the play-settings row icon ---------------------------------------

        private const string TipEnd = ". Red box: a missing part or organ (not fingers, toes or noses). Yellow box: a replacement part as simple as a prosthetic or simpler.";
        private const string TipOn = "Colonist bar health boxes: on" + TipEnd;
        private const string TipOff = "Colonist bar health boxes: off" + TipEnd;
        private static Texture2D icon;

        public static void DrawRowIcon(WidgetRow row)
        {
            // The row is also drawn while picking a landing site, where there is no colonist bar.
            if (InterfaceChangesMod.Settings == null || Current.ProgramState != ProgramState.Playing) return;
            if (icon == null) icon = ContentFinder<Texture2D>.Get("UI/IIHealthBoxes", false) ?? BaseContent.BadTex;
            bool on = InterfaceChangesMod.Settings.showHealthBoxes;
            row.ToggleableIcon(ref on, icon, on ? TipOn : TipOff, SoundDefOf.Mouseover_ButtonToggle);
            if (on != InterfaceChangesMod.Settings.showHealthBoxes) SetShown(on, "play settings icon");
        }
    }
}

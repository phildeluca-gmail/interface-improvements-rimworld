using System;
using System.Collections.Generic;
using System.Text;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Logger = InterfaceChanges.Utility.Logger;

namespace InterfaceChanges.Bindings
{
    // ii-architecture.md section 52. Keys for the reverse-designator buttons
    // that appear on a selected downed raider and have none, or (Strip) have a
    // key that is not a letter of the word. Vanilla builds
    // those buttons fresh every frame in Designator.CreateReverseDesignationGizmo,
    // copying Designator.hotKey into Command.hotKey, so the one place to set a
    // key is the designator's hotKey, once, when the reverse list is built.
    //
    // Build runs from KeyAssigner (startup): works out the letters, makes the
    // KeyBindingDefs, which then show in Options > Key Bindings and can be
    // rebound. Apply runs from ReverseButtonKeysPatch each time the game
    // builds its reverse designator list, and hangs the defs on the designators.
    public static class ReverseButtonKeys
    {
        private sealed class Target
        {
            public string TypeName;
            public string IdSuffix;
            public string Name;
            public Func<bool> Present;
            public Func<string> Label;
            public Func<KeyBindingDef> OwnKey;

            // True: our key takes the place of the designator's own working key.
            public bool Replaces;

            // True: the button also shows on our own downed people and on
            // corpses, so the Special keys (draft R, forbid F, power V) count
            // as taken. Reverse buttons are drawn first and the first button
            // drawn gets the key, so with R on Strip, drafting a group that has
            // one downed member would strip that member and draft nobody.
            public bool AvoidSpecial;
        }

        // Keyed by designator type, never by label. Select similar, Cancel and
        // Haul urgently already have fitting keys and are not listed.
        private static readonly Target[] Targets =
        {
            new Target
            {
                TypeName = typeof(Designator_Strip).FullName,
                IdSuffix = "Strip",
                Name = "Strip",
                Present = () => true,
                Label = () => "DesignatorStrip".Translate().ToString(),
                OwnKey = () => KeyBindingDefOf.Misc11,
                Replaces = true,
                AvoidSpecial = true,
            },
            new Target
            {
                TypeName = "AllowTool.Designator_FinishOff",
                IdSuffix = "FinishOff",
                Name = "Finish off (Allow Tool)",
                Present = () => AccessTools.TypeByName("AllowTool.Designator_FinishOff") != null,
                Label = AllowToolFinishOffLabel,
                OwnKey = AllowToolFinishOffKey,
            },
            new Target
            {
                TypeName = typeof(Designator_Adopt).FullName,
                IdSuffix = "Adopt",
                Name = "Adopt",
                Present = () => ModsConfig.BiotechActive,
                Label = () => "DesignatorAdopt".Translate().ToString(),
                OwnKey = () => null,
            },
        };

        // Categories whose keys act while any thing is selected on the map.
        // Misc and Special are left out on purpose: those keys only act on a
        // button that has to be on screen, and no raider shows one apart from
        // Cancel and Strip. Counting them leaves no free letter at all.
        private static readonly HashSet<string> LiveCategories = new HashSet<string>
        {
            "Development", "Game", "GameMapCamera", "MainTabs", "Modifiers", "AllowTool",
        };

        public static void Build(KeyPrefsData prefs, List<KeyBindingDef> generated)
        {
            var taken = new HashSet<KeyCode>();
            foreach (KeyBindingDef def in DefDatabase<KeyBindingDef>.AllDefs)
            {
                if (def.category != null && LiveCategories.Contains(def.category.defName))
                {
                    KeyAssigner.AddKeys(taken, def, prefs);
                }
            }

            // Cancel (C) sits beside ours on a raider with an order on it.
            // Select similar and Haul urgently are in Allow Tool's category.
            KeyAssigner.AddKeys(taken, KeyBindingDefOf.Designator_Cancel, prefs);

            var special = new HashSet<KeyCode>();
            foreach (KeyBindingDef def in DefDatabase<KeyBindingDef>.AllDefs)
            {
                if (def.category != null && def.category.defName == "SelectionSpecial")
                {
                    KeyAssigner.AddKeys(special, def, prefs);
                }
            }

            // Generated main tab, architect category and option keys.
            foreach (KeyBindingDef g in generated)
            {
                KeyAssigner.AddKeys(taken, g, null);
            }

            taken.Remove(KeyCode.None);

            KeyBindingCategoryDef cat = null;
            var given = new List<string>();
            var unbound = new List<string>();
            var skipped = new List<string>();
            foreach (Target t in Targets)
            {
                if (!t.Present())
                {
                    skipped.Add(t.Name + " (not in this game)");
                    continue;
                }

                KeyBindingDef own = t.OwnKey();
                if (!t.Replaces && own != null && HasKey(own, prefs))
                {
                    skipped.Add(t.Name + " (already has " + own.MainKeyLabel + ")");
                    continue;
                }

                string label = t.Label();
                if (label.NullOrEmpty())
                {
                    unbound.Add(t.Name + " [no label]");
                    continue;
                }

                HashSet<KeyCode> blocked = taken;
                if (t.AvoidSpecial)
                {
                    blocked = new HashSet<KeyCode>(taken);
                    blocked.UnionWith(special);
                }

                KeyCode key = Pick(label, blocked, out string tried);
                if (key != KeyCode.None)
                {
                    taken.Add(key);
                }
                else if (t.Replaces)
                {
                    // No letter of the word is free: the button keeps its own key.
                    KeyAssigner.AddKeys(taken, own, prefs);
                    skipped.Add(t.Name + " (keeps " + own.MainKeyLabel + ", every letter is taken: " + tried + ")");
                    continue;
                }

                // Misc, Special and Architect are not in this list: binding a
                // key in the options window wipes it from every category listed,
                // and those may share a letter with ours (see above).
                if (cat == null)
                {
                    cat = KeyAssigner.MakeCategory("IC_SelectedButtons", "Interface Improvements - buttons on a selected thing",
                        "Development", "Game", "GameMapCamera", "MainTabs", "IC_MainTabs", "AllowTool");
                }

                KeyBindingDef kb = KeyAssigner.MakeDef("IC_Sel_" + t.IdSuffix, "Selected: " + label, cat, key);
                generated.Add(kb);
                GeneratedKeys.ReverseButtons[t.TypeName] = kb;
                if (key != KeyCode.None)
                {
                    given.Add(label + " " + key);
                }
                else
                {
                    unbound.Add(label + " [every letter is taken: " + tried + "]");
                }
            }

            Logger.Info("Selected-thing button keys: given " + Join(given) + "; unbound " + Join(unbound)
                + "; skipped " + Join(skipped) + ".");
        }

        // Called with the freshly built reverse designator list. Sets hotKey
        // where we made a key for that type: Strip's own key gives way, any
        // other designator with a working key of its own is left alone. After
        // a language change the game has thrown our key defs away until it is
        // restarted; a key that is no longer registered is not hung on anything.
        public static void Apply(List<Designator> designators)
        {
            if (designators == null || GeneratedKeys.ReverseButtons.Count == 0)
            {
                return;
            }

            KeyPrefsData prefs = KeyPrefs.KeyPrefsData;
            if (prefs == null)
            {
                return;
            }

            int set = 0;
            foreach (Designator d in designators)
            {
                if (d != null && GeneratedKeys.ReverseButtons.TryGetValue(d.GetType().FullName, out KeyBindingDef kb)
                    && prefs.keyPrefs.ContainsKey(kb)
                    && (d is Designator_Strip || d.hotKey == null || !HasKey(d.hotKey, prefs)))
                {
                    d.hotKey = kb;
                    set++;
                }
            }

            Logger.Info("Selected-thing button keys: " + set + " reverse designator(s) given their key.");
        }

        private static bool HasKey(KeyBindingDef def, KeyPrefsData prefs)
        {
            HashSet<KeyCode> keys = KeyAssigner.EffectiveKeys(def, prefs);
            keys.Remove(KeyCode.None);
            return keys.Count > 0;
        }

        private static string Join(List<string> items)
        {
            return items.Count == 0 ? "none" : string.Join(", ", items.ToArray());
        }

        // First letter of the label; then the first letter of each further
        // word; then the remaining letters in order. Letters only. tried lists
        // every letter looked at, for the log.
        private static KeyCode Pick(string label, HashSet<KeyCode> taken, out string tried)
        {
            var order = new List<char>();
            string[] words = label.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string w in words)
            {
                order.Add(w[0]);
            }

            foreach (char c in label)
            {
                order.Add(c);
            }

            var seen = new HashSet<char>();
            var sb = new StringBuilder();
            foreach (char c in order)
            {
                if (!((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z')))
                {
                    continue;
                }

                char up = char.ToUpperInvariant(c);
                if (!seen.Add(up))
                {
                    continue;
                }

                if (sb.Length > 0) sb.Append(' ');
                sb.Append(up);
                if (Enum.TryParse(up.ToString(), out KeyCode code) && !taken.Contains(code))
                {
                    tried = sb.ToString();
                    return code;
                }
            }

            tried = sb.ToString();
            return KeyCode.None;
        }

        // Allow Tool is read by reflection only: its ThingDesignatorDef
        // "FinishOffDesignator" holds the label and the (unbound) hotkeyDef.
        private static Def FinishOffDef()
        {
            Type defType = AccessTools.TypeByName("AllowTool.ThingDesignatorDef");
            return defType == null ? null : GenDefDatabase.GetDefSilentFail(defType, "FinishOffDesignator", false);
        }

        private static string AllowToolFinishOffLabel()
        {
            Def def = FinishOffDef();
            return def == null ? null : def.label;
        }

        private static KeyBindingDef AllowToolFinishOffKey()
        {
            Def def = FinishOffDef();
            return def == null ? null : AccessTools.Field(def.GetType(), "hotkeyDef")?.GetValue(def) as KeyBindingDef;
        }
    }
}

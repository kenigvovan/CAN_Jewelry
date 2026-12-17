using System;
using System.Collections.Generic;
using System.Reflection;
using Vintagestory.API.Common;

namespace canjewelry.src.api
{
    /// <summary>
    /// Socket rules and item group members contributed by other mods from code. Applied in game
    /// on every start, under the config's own rules. Also merged into the config defaults, which
    /// are built in StartPre - register from your StartPre at a lower ExecuteOrder to land in the
    /// config file on the first start; later registrations only warn.
    /// </summary>
    /// <remarks>
    /// Static, so in a local game the client and the server thread both write here. Every write
    /// holds <see cref="sync"/> and every read hands out a copy taken under it.
    /// </remarks>
    public static class CANJewelryRegistry
    {
        private static readonly object sync = new object();

        private static readonly Dictionary<string, int[]> extraSocketCounts = new Dictionary<string, int[]>();
        private static readonly Dictionary<string, Config.CustomVariantSocketsTiers> extraVariantSockets
            = new Dictionary<string, Config.CustomVariantSocketsTiers>();
        private static readonly Dictionary<string, HashSet<string>> extraItemGroupMembers
            = new Dictionary<string, HashSet<string>>();
        private static readonly List<string> materialAttributeKeys = new List<string>();
        private static readonly Dictionary<string, float> extraCaratBudgets = new Dictionary<string, float>();

        internal static IReadOnlyDictionary<string, float> ExtraCaratBudgets
        {
            get { lock (sync) return new Dictionary<string, float>(extraCaratBudgets); }
        }

        /// <summary>
        /// How many carats of gems all sockets of matching items may hold together, e.g.
        /// <c>RegisterDefaultCaratBudget("canjewelryadornments:ring-trinity-*", 3.75f)</c>: three
        /// sockets that fit 1.5 ct each, but not three such gems at once. The config's
        /// GemCarats.CaratBudgets and an item's "cancaratbudget" attribute win over this; the
        /// config's CaratBudgetEnabled turns budgets off altogether. Read at encrusting time, so
        /// registering late is fine.
        /// </summary>
        public static void RegisterDefaultCaratBudget(string itemCodeWildcard, float carats)
        {
            if (string.IsNullOrEmpty(itemCodeWildcard) || carats <= 0) return;
            lock (sync) extraCaratBudgets[itemCodeWildcard] = carats;
        }

        /// <summary>
        /// Set once the core has consumed the registry; only controls warnings. Cleared by the
        /// core's constructor at the start of every mod-load run: the registry is static while the
        /// Pre phase runs once per side in a local game, so without the reset the second run's
        /// replayed registrations would all warn spuriously.
        /// </summary>
        internal static bool Sealed { get; set; }

        /// <summary>Set by the core so late registrations can be reported. May be null.</summary>
        internal static ILogger Logger { get; set; }

        internal static IReadOnlyDictionary<string, int[]> ExtraSocketCounts
        {
            get { lock (sync) return new Dictionary<string, int[]>(extraSocketCounts); }
        }

        internal static IReadOnlyCollection<Config.CustomVariantSocketsTiers> ExtraVariantSockets
        {
            get { lock (sync) return new List<Config.CustomVariantSocketsTiers>(extraVariantSockets.Values); }
        }

        internal static IReadOnlyDictionary<string, HashSet<string>> ExtraItemGroupMembers
        {
            get
            {
                lock (sync)
                {
                    var copy = new Dictionary<string, HashSet<string>>(extraItemGroupMembers.Count);
                    foreach (var pair in extraItemGroupMembers) copy[pair.Key] = new HashSet<string>(pair.Value);
                    return copy;
                }
            }
        }

        /// <summary>
        /// Material attribute keys, in priority order: the core's base set first, then whatever
        /// content mods added. Read by CANItemWearable when naming an item.
        /// </summary>
        public static IReadOnlyList<string> MaterialAttributeKeys
        {
            get { lock (sync) return materialAttributeKeys.ToArray(); }
        }

        /// <summary>
        /// Default socket layout for items matching a wildcard code, e.g.
        /// <c>RegisterDefaultSockets("canjewelry:canring-*", 1)</c>.
        /// Re-registering the same wildcard overwrites; it never duplicates.
        /// </summary>
        public static void RegisterDefaultSockets(string itemCodeWildcard, params int[] socketTiers)
        {
            if (string.IsNullOrEmpty(itemCodeWildcard) || socketTiers == null) return;
            if (Sealed) WarnIfSealed(nameof(RegisterDefaultSockets), itemCodeWildcard, Assembly.GetCallingAssembly());
            int[] copy = (int[])socketTiers.Clone();
            lock (sync) extraSocketCounts[itemCodeWildcard] = copy;
        }

        /// <summary>
        /// Default socket layout that varies by the value of one key — the case of a tiara whose
        /// socket count depends on its "carcassus" metal.
        /// Keyed by item code, so re-registering the same item replaces the whole entry.
        /// <para>
        /// <paramref name="variantKey"/> is looked up on the stack attributes first and then among
        /// the item's own code variants, so it works for both ways an adornment can carry its
        /// material: "carcassus" on a tiara's stack, or the "loop" variant group of a coronet whose
        /// metal lives in its code (cancoronet-gold).
        /// </para>
        /// </summary>
        public static void RegisterDefaultVariantSockets(string itemCode, string variantKey,
                                                         IDictionary<string, int[]> tiersByVariantValue)
        {
            if (string.IsNullOrEmpty(itemCode) || string.IsNullOrEmpty(variantKey)) return;
            if (tiersByVariantValue == null || tiersByVariantValue.Count == 0) return;
            if (Sealed) WarnIfSealed(nameof(RegisterDefaultVariantSockets), itemCode, Assembly.GetCallingAssembly());

            var copy = new Dictionary<string, int[]>(tiersByVariantValue.Count);
            foreach (var pair in tiersByVariantValue)
            {
                if (pair.Value == null) continue;
                copy[pair.Key] = (int[])pair.Value.Clone();
            }

            var entry = new Config.CustomVariantSocketsTiers(itemCode, variantKey, copy);
            lock (sync) extraVariantSockets[itemCode] = entry;
        }

        /// <summary>
        /// Adds code fragments to a "$group" used by the config — most importantly "jewelry",
        /// which decides both the $jewelry group and which gems may be encrusted into which items.
        /// Additive: several mods can contribute to the same group.
        /// </summary>
        public static void RegisterItemGroupMembers(string groupName, params string[] codeFragments)
        {
            if (string.IsNullOrEmpty(groupName) || codeFragments == null || codeFragments.Length == 0) return;
            if (Sealed) WarnIfSealed(nameof(RegisterItemGroupMembers), groupName, Assembly.GetCallingAssembly());

            lock (sync)
            {
                if (!extraItemGroupMembers.TryGetValue(groupName, out var set))
                {
                    set = new HashSet<string>();
                    extraItemGroupMembers[groupName] = set;
                }
                foreach (string fragment in codeFragments)
                {
                    if (!string.IsNullOrEmpty(fragment)) set.Add(fragment);
                }
            }
        }

        /// <summary>
        /// Adds stack attributes that name an item's material, appended after the core's base set.
        /// Only needed for jewelry using a material key the core does not know.
        /// </summary>
        public static void RegisterMaterialAttributeKeys(params string[] attributeKeys)
        {
            if (attributeKeys == null) return;
            lock (sync)
            {
                foreach (string key in attributeKeys)
                {
                    if (string.IsNullOrEmpty(key) || materialAttributeKeys.Contains(key)) continue;
                    materialAttributeKeys.Add(key);
                }
            }
        }

        /// <summary>
        /// Seeds the base material keys. Called by the core before anything reads the registry;
        /// separate from the public API so the base set stays first in priority order.
        /// </summary>
        internal static void SeedMaterialAttributeKeys(params string[] attributeKeys)
        {
            if (attributeKeys == null) return;
            lock (sync)
            {
                for (int i = 0; i < attributeKeys.Length; i++)
                {
                    string key = attributeKeys[i];
                    if (string.IsNullOrEmpty(key) || materialAttributeKeys.Contains(key)) continue;
                    materialAttributeKeys.Insert(Math.Min(i, materialAttributeKeys.Count), key);
                }
            }
        }

        private static void WarnIfSealed(string method, string subject, Assembly callingAssembly)
        {
            if (!Sealed) return;
            string caller = callingAssembly?.GetName()?.Name ?? "unknown assembly";
            Logger?.Warning(
                "[canjewelry] {0}(\"{1}\") from {2} arrived after config defaults were built. " +
                "It applies in game already, but reaches the config file only from the next start.", method, subject, caller);
        }
    }
}

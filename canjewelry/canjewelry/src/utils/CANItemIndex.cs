using System;
using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.Util;

namespace canjewelry.src.utils
{
    /// <summary>
    /// The world's items bucketed by domain and by the first part of the code, so that a few
    /// hundred config rules do not each walk every item. <see cref="Search"/> gives the same items,
    /// in the same order, as IWorldAccessor.SearchItems: the buckets only narrow the candidates,
    /// the match itself is still WildcardUtil's.
    /// </summary>
    internal sealed class CANItemIndex
    {
        private readonly List<Item> all = new List<Item>();
        private readonly Dictionary<string, List<Item>> byHead = new Dictionary<string, List<Item>>();
        private readonly Dictionary<string, List<Item>> byDomain = new Dictionary<string, List<Item>>();
        private readonly Dictionary<string, Dictionary<string, List<Item>>> byDomainHead = new Dictionary<string, Dictionary<string, List<Item>>>();

        public CANItemIndex(IEnumerable<Item> items)
        {
            if (items == null) return;
            foreach (Item item in items)
            {
                // Same filter as GameMain.SearchItems.
                if (item?.Code == null || item.IsMissing) continue;

                string domain = item.Code.Domain;
                string head = FoldedHead(item.Code.Path);

                all.Add(item);
                Bucket(byHead, head).Add(item);
                Bucket(byDomain, domain).Add(item);
                if (!byDomainHead.TryGetValue(domain, out var heads))
                {
                    heads = new Dictionary<string, List<Item>>();
                    byDomainHead[domain] = heads;
                }
                Bucket(heads, head).Add(item);
            }
        }

        public Item[] Search(AssetLocation wildcard)
        {
            string needle = wildcard?.Path;
            if (string.IsNullOrEmpty(needle)) return Array.Empty<Item>();

            string head = NeedleHead(needle);
            List<Item> candidates;
            if (wildcard.Domain == "*")
            {
                candidates = head == null ? all : Get(byHead, head);
            }
            else if (head == null)
            {
                candidates = Get(byDomain, wildcard.Domain);
            }
            else
            {
                candidates = byDomainHead.TryGetValue(wildcard.Domain, out var heads) ? Get(heads, head) : null;
            }
            if (candidates == null || candidates.Count == 0) return Array.Empty<Item>();

            var found = new List<Item>();
            foreach (Item item in candidates)
            {
                if (WildcardUtil.Match(needle, item.Code.Path)) found.Add(item);
            }
            return found.ToArray();
        }

        /// <summary>
        /// The literal part of the needle before its first dash, or null when that part holds a
        /// wildcard or the needle is a regex - those can match any head.
        /// </summary>
        private static string NeedleHead(string needle)
        {
            if (needle[0] == '@') return null;
            int dash = needle.IndexOf('-');
            int end = dash < 0 ? needle.Length : dash;
            int star = needle.IndexOf('*');
            if (star >= 0 && star < end) return null;
            return Fold(needle, end);
        }

        private static string FoldedHead(string path)
        {
            int dash = path.IndexOf('-');
            return Fold(path, dash < 0 ? path.Length : dash);
        }

        // Coarser than WildcardUtil's case-insensitive compare, so any two characters it calls
        // equal fold to the same key.
        private static string Fold(string s, int length)
        {
            var chars = new char[length];
            for (int i = 0; i < length; i++)
            {
                char c = s[i];
                if (c >= 0x80) c = char.ToUpperInvariant(c);
                if (c >= 0x60 && c < 0x80) c = (char)(c - 0x20);
                chars[i] = c;
            }
            return new string(chars);
        }

        private static List<Item> Bucket(Dictionary<string, List<Item>> dict, string key)
        {
            if (!dict.TryGetValue(key, out var list))
            {
                list = new List<Item>();
                dict[key] = list;
            }
            return list;
        }

        private static List<Item> Get(Dictionary<string, List<Item>> dict, string key)
            => dict.TryGetValue(key, out var list) ? list : null;
    }
}

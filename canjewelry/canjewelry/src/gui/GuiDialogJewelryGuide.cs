using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using canjewelry.src.utils;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace canjewelry.src.gui
{
    /// <summary>
    /// The jewelry guide, drawn in the mod's own theme (<see cref="CANGuiTheme"/>): tabs on top,
    /// the entries of the open tab on the left, the page of the chosen entry on the right; both
    /// sides scroll. Pages are VTML with item icons mixed in, which VTML itself cannot express.
    /// </summary>
    public class GuiDialogJewelryGuide : GuiDialog
    {
        public override string ToggleKeyCombinationCode => "canjewelryguide";

        private const double ListW = 260, PageW = 600, AreaH = 440;
        private const double TabY = 32, TabH = 26, Top = TabY + TabH + 10;
        private const double PageX = ListW + 34;
        private const double TotalW = PageX + PageW + 20;

        // Tier colours from the config, as in the tooltip; the old fixed ones when it has none.
        private static string ColTier(int tier) => CANVtml.TierColor(tier)
            ?? (tier >= 3 ? "#B45CE0" : tier == 2 ? "#5A7BFF" : "#2FE147");
        private const string ColHeader = "#FFD98A";
        private const string ColHint = "#B8A898";

        // Stats where a smaller (more negative) value helps the player.
        private static readonly HashSet<string> LowerIsBetter = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "hungerrate", "armorDurabilityLoss", "armorWalkSpeedAffectedness", "animalSeekingRange", "animalHarvestingTime",
        };

        private int currentTab;
        // The entry open on each tab, kept while the window is open and between opens.
        private readonly Dictionary<int, string> selectedByTab = new Dictionary<int, string>();
        // Where the list was scrolled to, so picking an entry further down does not jump it back.
        private float listScroll;

        private readonly Dictionary<int, string> tierMetals = new Dictionary<int, string>();
        private readonly Dictionary<int, string> tierSizes = new Dictionary<int, string>();

        public GuiDialogJewelryGuide(ICoreClientAPI capi) : base(capi) { }

        /// <summary>One line of the list: a page to open, or (with no page) a heading over the lines below it.</summary>
        private sealed class Entry
        {
            public string Id;
            public string Label;
            public ItemStack Icon;
            public Action<Page> Fill;
            public bool IsHeading => Fill == null;
        }

        public override void OnGuiOpened()
        {
            base.OnGuiOpened();
            // Rebuilt on every open: config and installed companion mods can change between opens.
            tierMetals.Clear();
            tierSizes.Clear();
            LoadTierMetals();
            LoadTierSizes();
            listScroll = 0;
            ComposeDialog();
        }

        private void ComposeDialog()
        {
            List<Entry> entries;
            try
            {
                entries = BuildEntries(currentTab);
            }
            catch (Exception e)
            {
                capi.Logger.Error("[canjewelry] guide tab {0} failed: {1}", currentTab, e);
                entries = new List<Entry>();
            }

            Entry selected = ResolveSelected(entries);
            CairoFont font = CANGuiTheme.TextFont();

            var page = new Page(capi, font);
            try
            {
                selected?.Fill(page);
            }
            catch (Exception e)
            {
                capi.Logger.Error("[canjewelry] guide page {0} failed: {1}", selected?.Id, e);
                page.Text("guide page failed: " + VtmlEscape(e.Message));
            }

            ElementBounds bg = ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding);
            bg.BothSizing = ElementSizing.FitToChildren;
            ElementBounds dlg = ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.CenterMiddle);

            ElementBounds listText = ElementBounds.Fixed(0, Top, ListW, AreaH);
            ElementBounds listClip = listText.ForkBoundingParent();
            ElementBounds listScrollBounds = listClip.CopyOffsetedSibling(ListW + 4, 0, 0, 0).WithFixedWidth(16);

            ElementBounds pageText = ElementBounds.Fixed(PageX, Top, PageW, AreaH);
            ElementBounds pageClip = pageText.ForkBoundingParent();
            ElementBounds pageScrollBounds = pageClip.CopyOffsetedSibling(PageW + 4, 0, 0, 0).WithFixedWidth(16);

            var c = capi.Gui.CreateCompo("canjewelryguide", dlg)
                .AddJewelDialogBG(bg)
                .AddDialogTitleBar(G("title"), OnTitleBarClose)
                .BeginChildElements(bg);

            AddTabs(c);
            c.AddJewelHelp(G("help"), ElementBounds.Fixed(TotalW - 22, TabY + 2, 22, 22));

            // The tabs stand on a gold line; sunken panels lie under the list and the page.
            c.AddJewelDivider(ElementBounds.Fixed(0, TabY + TabH - 4, TotalW, 8));
            c.AddJewelPanel(ElementBounds.Fixed(-6, Top - 4, ListW + 26, AreaH + 8));
            c.AddJewelPanel(ElementBounds.Fixed(PageX - 8, Top - 4, PageW + 32, AreaH + 8));

            c.BeginClip(listClip)
                .AddRichtext(BuildList(entries, selected, font), listText, "list")
                .EndClip()
                .AddVerticalScrollbar(v => OnScroll("list", v), listScrollBounds, "listscroll");
            c.BeginClip(pageClip)
                .AddRichtext(page.ToArray(), pageText, "page")
                .EndClip()
                .AddVerticalScrollbar(v => OnScroll("page", v), pageScrollBounds, "pagescroll");

            c.EndChildElements();
            SingleComposer = c.Compose();

            SetHeights("list", "listscroll");
            SetHeights("page", "pagescroll");

            // Put the list back where it was; the page of a new entry starts at its top.
            GuiElementScrollbar listBar = SingleComposer.GetScrollbar("listscroll");
            if (listBar != null && listScroll > 0)
            {
                listBar.CurrentYPosition = listScroll;
                listBar.TriggerChanged();
            }
        }

        private void AddTabs(GuiComposer c)
        {
            string[] names =
            {
                G("tab-getting-started"), G("tab-jewelry-sockets"), G("tab-gems-buffs"),
                G("tab-cutting-styles"), G("tab-panning"), G("tab-crafts"),
            };

            // The lang captions carry padding spaces for the old vanilla tabs; the buttons pad themselves.
            CairoFont font = CANGuiTheme.ButtonFont();
            const double gap = 4;
            double[] widths = new double[names.Length];
            double total = 0;
            for (int i = 0; i < names.Length; i++)
            {
                names[i] = names[i].Trim();
                widths[i] = CANGuiTheme.ButtonWidthFor(names[i], font, 12);
                total += widths[i];
            }

            // Room is left for the help badge at the right; long translations squeeze the tabs.
            double room = TotalW - 30 - gap * (names.Length - 1);
            double squeeze = total > room ? room / total : 1;

            double x = 0;
            for (int i = 0; i < names.Length; i++)
            {
                int index = i;
                double w = Math.Floor(widths[i] * squeeze);
                c.AddJewelButton(names[i], currentTab == i, () =>
                {
                    currentTab = index;
                    listScroll = 0;
                    capi.Event.EnqueueMainThreadTask(ComposeDialog, "canjewelry-guide-tab");
                }, ElementBounds.Fixed(x, TabY, w, TabH), tab: true);
                x += w + gap;
            }
        }

        private Entry ResolveSelected(List<Entry> entries)
        {
            selectedByTab.TryGetValue(currentTab, out string id);
            Entry found = id == null ? null : entries.FirstOrDefault(e => !e.IsHeading && e.Id == id);
            found ??= entries.FirstOrDefault(e => !e.IsHeading);
            if (found != null) selectedByTab[currentTab] = found.Id;
            return found;
        }

        private RichTextComponentBase[] BuildList(List<Entry> entries, Entry selected, CairoFont font)
        {
            var components = new List<RichTextComponentBase>();
            void Vtml(string vtml) => components.AddRange(VtmlUtil.Richtextify(capi, vtml, font));

            bool first = true;
            foreach (Entry entry in entries)
            {
                // Headings are quieter than the selected entry, which is the one gold line.
                if (entry.IsHeading)
                {
                    Vtml((first ? "" : "<br>") + CANVtml.Color(VtmlEscape(entry.Label), ColHint) + "<br>");
                    first = false;
                    continue;
                }
                first = false;

                if (entry.Icon != null)
                {
                    components.Add(new ItemstackTextComponent(capi, entry.Icon, 24, 4, EnumFloat.Inline)
                    {
                        VerticalAlign = EnumVerticalAlign.Middle,
                        ShowStacksize = false,
                    });
                }

                if (entry == selected)
                {
                    Vtml(CANVtml.Color("<strong>" + VtmlEscape(entry.Label) + "</strong>", CANGuiTheme.SelectedHex) + "<br>");
                    continue;
                }

                string id = entry.Id;
                components.Add(new EntryLink(capi, entry.Label, font, () =>
                {
                    selectedByTab[currentTab] = id;
                    capi.Event.EnqueueMainThreadTask(ComposeDialog, "canjewelry-guide-entry");
                })
                {
                    VerticalAlign = EnumVerticalAlign.Middle,
                });
                Vtml("<br>");
            }

            if (components.Count == 0) Vtml(VtmlEscape(G("panning-no-data")));
            return components.ToArray();
        }

        /// <summary>
        /// A list entry: plain text in the page colour with a hand cursor. The vanilla link draws
        /// in the orange button colour and underlines itself, which reads as a web page.
        /// </summary>
        private sealed class EntryLink : RichTextComponent
        {
            private readonly Action onClick;
            private bool pressed;

            public EntryLink(ICoreClientAPI api, string text, CairoFont font, Action onClick) : base(api, text, font)
            {
                this.onClick = onClick;
                MouseOverCursor = "linkselect";
            }

            private bool Inside(double x, double y)
            {
                double offsetX = GetFontOrientOffsetX();
                return BoundsPerLine != null && BoundsPerLine.Any(b => b.PointInside(x - offsetX, y));
            }

            public override void OnMouseDown(MouseEvent args) => pressed = Inside(args.X, args.Y);

            public override void OnMouseUp(MouseEvent args)
            {
                if (pressed && Inside(args.X, args.Y))
                {
                    args.Handled = true;
                    onClick?.Invoke();
                }
                pressed = false;
            }
        }

        private void SetHeights(string textKey, string scrollKey)
        {
            GuiElementRichtext rt = SingleComposer?.GetRichtext(textKey);
            GuiElementScrollbar sc = SingleComposer?.GetScrollbar(scrollKey);
            if (rt == null || sc == null) return;
            // TotalHeight is in scaled pixels, the bounds are not.
            sc.SetHeights((float)AreaH, (float)Math.Max(AreaH, rt.TotalHeight / RuntimeEnv.GUIScale));
        }

        private void OnScroll(string textKey, float value)
        {
            GuiElementRichtext rt = SingleComposer?.GetRichtext(textKey);
            if (rt == null) return;
            if (textKey == "list") listScroll = value;
            // Inside its clip the text starts at 0 (ForkBoundingParent moved it there).
            rt.Bounds.fixedY = -value;
            rt.Bounds.CalcWorldBounds();
        }

        private void OnTitleBarClose() => TryClose();

        // ── pages ────────────────────────────────────────────────────────────────

        /// <summary>
        /// The rich text of one page, written a piece at a time. Blank lines are not doubled: a
        /// header after a paragraph gets one empty line before it, not two.
        /// </summary>
        private sealed class Page
        {
            private readonly ICoreClientAPI capi;
            private readonly CairoFont font;
            private readonly List<RichTextComponentBase> components = new List<RichTextComponentBase>();
            // The page so far is empty or ends with an empty line.
            private bool spaced = true;

            public Page(ICoreClientAPI capi, CairoFont font)
            {
                this.capi = capi;
                this.font = font;
            }

            private void Add(string vtml) => components.AddRange(VtmlUtil.Richtextify(capi, vtml, font));

            public void Text(string vtml)
            {
                Add(vtml);
                spaced = false;
            }

            public void Gap()
            {
                if (!spaced) Add("<br>");
                spaced = true;
            }

            public void Icon(ItemStack stack, double size = 32, double padding = 6)
            {
                if (stack == null) return;
                components.Add(new ItemstackTextComponent(capi, stack, size, padding, EnumFloat.Inline)
                {
                    VerticalAlign = EnumVerticalAlign.Middle,
                    ShowStacksize = false,
                });
                spaced = false;
            }

            /// <summary>The page's title, with an icon of what it is about when there is one.</summary>
            public void Title(string text, ItemStack icon = null)
            {
                Icon(icon, 48, 8);
                Row(CANVtml.Color("<font size=\"20\"><strong>" + VtmlEscape(text) + "</strong></font>", ColHeader));
                Gap();
            }

            public void Header(string text)
            {
                Gap();
                Row(CANVtml.Color("<strong>" + VtmlEscape(text) + "</strong>", ColHeader));
            }

            public void Body(string text, bool spaceAfter = true)
            {
                Row(VtmlEscape(text));
                if (spaceAfter) Gap();
            }

            /// <summary>One line of ready VTML.</summary>
            public void Row(string vtml) => Text(vtml + "<br>");

            public void Line(string text, string color) => Row(CANVtml.Color(VtmlEscape(text), color));

            public RichTextComponentBase[] ToArray() => components.ToArray();
        }

        private List<Entry> BuildEntries(int tab)
        {
            switch (tab)
            {
                case 1: return JewelryEntries();
                case 2: return GemEntries();
                case 3: return CuttingEntries();
                case 4: return PanningEntries();
                case 5: return CraftsEntries();
                default: return GettingStartedEntries();
            }
        }

        private static Entry Heading(string label) => new Entry { Id = "h:" + label, Label = label };

        // ── tiers ────────────────────────────────────────────────────────────────

        private static string TierTag(int tier)
            => CANVtml.Color("<strong>" + VtmlEscape(Lang.Get("canjewelry:guide-tier", tier)) + "</strong>", ColTier(tier));

        private static string TierTags(int[] tiers) => tiers == null ? "" : string.Join("   ", tiers.Select(TierTag));

        /// <summary>One line per socket tier: its metals and the gem size it takes, and the gem weights when carats are on.</summary>
        private void TierLegend(Page p, bool withCarats)
        {
            // In "tiers" capacity mode weights do not decide the fit, so they are not shown.
            var cfgCarats = canjewelry.config?.GemCarats;
            var carats = withCarats && cfgCarats != null && cfgCarats.CapacityByCarats ? cfgCarats : null;
            for (int tier = 1; tier <= 3; tier++)
            {
                p.Row(TierTag(tier) + "   " + VtmlEscape(Lang.Get("canjewelry:guide-tier-legend",
                    TierMetals(tier), Decapitalize(TierSize(tier)))));
                string range = CaratsOfSize(carats, tier);
                if (range.Length > 0) p.Line("      " + range, ColHint);
            }
        }

        private void SizesPage(Page p, string title)
        {
            p.Title(title);
            TierLegend(p, true);
            if (canjewelry.config?.GemCarats?.CapacityByCarats != true) return;
            p.Gap();
            p.Body(G("carats-hint"));
        }

        // ── getting started ──────────────────────────────────────────────────────

        private List<Entry> GettingStartedEntries()
        {
            var entries = new List<Entry>
            {
                new Entry
                {
                    Id = "overview", Label = G("overview-title"),
                    Fill = p => { p.Title(G("overview-title")); p.Body(G("overview-body")); }
                }
            };

            for (int step = 1; step <= 6; step++)
            {
                int s = step;
                entries.Add(new Entry
                {
                    Id = "step-" + s, Label = G("step-" + s + "-title"),
                    Fill = p =>
                    {
                        p.Title(G("step-" + s + "-title"));
                        p.Body(s == 4
                            ? Lang.Get("canjewelry:guide-step-4-body", TierMetals(1), TierMetals(2), TierMetals(3))
                            : G("step-" + s + "-body"));
                        if (s == 6) TierLegend(p, false);
                    }
                });
            }

            entries.Add(new Entry
            {
                Id = "tiers", Label = G("section-gem-size-vs-tier"),
                Fill = p => SizesPage(p, G("section-gem-size-vs-tier"))
            });
            return entries;
        }

        // ── jewelry & sockets ────────────────────────────────────────────────────

        private List<Entry> JewelryEntries()
        {
            var cfg = canjewelry.config;
            var entries = new List<Entry>
            {
                new Entry
                {
                    Id = "about", Label = G("entry-about"),
                    Fill = p =>
                    {
                        p.Title(G("tab-jewelry-sockets").Trim());
                        p.Body(G("jewelry-carats-hint"));
                        TierLegend(p, false);
                    }
                }
            };

            // Pieces whose sockets vary by metal or design are listed separately below. The rules
            // come from the config and from content mods' registered defaults - a brooch's designs
            // are only in the latter until an admin writes them out.
            var variantRules = new List<Config.CustomVariantSocketsTiers>();
            if (cfg != null) variantRules.AddRange(cfg.custom_variants_sockets_tiers.Where(r => r?.ItemCode != null));
            foreach (var rule in api.CANJewelryRegistry.ExtraVariantSockets)
            {
                if (rule?.ItemCode != null && !variantRules.Any(r => r.ItemCode == rule.ItemCode)) variantRules.Add(rule);
            }
            var customCodes = new HashSet<string>();
            foreach (var cvst in variantRules) customCodes.Add(ItemKey(cvst.ItemCode));

            // One row per item and distinct socket layout: variants that differ (a fang pendant and a
            // five-disc necklace) get a row each under their own name, the left and the right ring
            // of the same layout share one.
            var seen = new HashSet<string>();
            var layoutsPerKey = new Dictionary<string, int>();
            var found = new List<(Item Item, ItemStack Stack, string Key, string Layout, int Sockets, int[] Tiers)>();
            foreach (Item item in capi.World.Items)
            {
                if (item?.Code == null || item.Code.Domain != "canjewelry" || item.Attributes == null) continue;

                int[] tiers = item.Attributes[CANJWConstants.SOCKETS_TIERS_STRING].AsArray<int>(null);
                // A piece may give only its tiers (a pendant: "cansocketstiers": [2]) - one socket each.
                int sockets = item.Attributes[CANJWConstants.SOCKETS_NUMBER_STRING].AsInt(tiers?.Length ?? 0);
                if (sockets <= 0) continue;

                string key = item.Code.FirstCodePart();
                if (customCodes.Contains(key)) continue;

                if (tiers == null || tiers.Length == 0)
                {
                    tiers = new int[sockets];
                    for (int i = 0; i < sockets; i++) tiers[i] = 1;
                }
                var stack = new ItemStack(item);
                string layout = key + "|" + sockets + "|" + FormatTiers(tiers) + "|" + BudgetOf(stack);
                if (!seen.Add(layout)) continue;
                layoutsPerKey[key] = layoutsPerKey.TryGetValue(key, out int n) ? n + 1 : 1;
                found.Add((item, stack, key, layout, sockets, tiers));
            }

            var rows = found
                .Select(f => (f.Stack, f.Layout, f.Sockets, f.Tiers,
                    Label: layoutsPerKey[f.Key] > 1 ? f.Stack.GetName() : PrettyItemLabel(f.Item.Code.ToString())))
                .OrderBy(r => r.Sockets)
                .ThenBy(r => r.Label, StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (rows.Count > 0) entries.Add(Heading(G("section-simple-jewelry")));
            foreach (var row in rows)
            {
                var r = row;
                entries.Add(new Entry
                {
                    Id = "j:" + r.Layout, Label = r.Label, Icon = r.Stack,
                    Fill = p =>
                    {
                        p.Title(r.Label, r.Stack);
                        p.Row(VtmlEscape(Lang.Get("canjewelry:guide-sockets", r.Sockets)) + "   " + TierTags(r.Tiers));
                        BudgetLine(p, r.Stack);
                    }
                });
            }

            if (variantRules.Count > 0) entries.Add(Heading(G("section-metal-scaled-jewelry")));
            foreach (var rule in variantRules)
            {
                var cvst = rule;
                // The config code carries wildcards, so the icon comes from any resolved variant.
                Item variant = capi.World.SearchItems(new AssetLocation(cvst.ItemCode + "-*"))?.FirstOrDefault(i => !i.IsMissing);
                ItemStack stack = variant != null ? new ItemStack(variant) : null;
                string label = PrettyItemLabel(cvst.ItemCode);

                entries.Add(new Entry
                {
                    Id = "v:" + cvst.ItemCode, Label = label, Icon = stack,
                    Fill = p =>
                    {
                        p.Title(label, stack);
                        BudgetLine(p, stack);
                        if (cvst.SocketTiers == null) return;
                        p.Header(G("col-variant"));
                        // The catch-all row goes last, under the named metals and designs.
                        foreach (var kv in cvst.SocketTiers.OrderBy(kv => kv.Key == "*" ? 1 : 0))
                        {
                            p.Row(VtmlEscape(VariantLabel(cvst.ItemCode, kv.Key)) + "   " + TierTags(kv.Value));
                        }
                    }
                });
            }

            return entries;
        }

        // ── gems & buffs ─────────────────────────────────────────────────────────

        private List<Entry> GemEntries()
        {
            var cfg = canjewelry.config;
            var entries = new List<Entry>
            {
                new Entry
                {
                    Id = "about", Label = G("entry-about"),
                    Fill = p =>
                    {
                        p.Title(G("tab-gems-buffs").Trim());
                        p.Body(G("gems-intro"));
                        p.Body(G("gems-note-negative"));
                    }
                }
            };
            if (cfg == null) return entries;

            var gems = new List<(string Type, string Name, ItemStack Stack, IEnumerable<string> Stats)>();
            foreach (var kv in cfg.PossibleGemBuffs)
            {
                // Gem types whose items do not exist in this world come from companion mods that
                // are not installed - listing them would promise gems the player cannot obtain.
                Item gemItem = KnownItem(new AssetLocation("canjewelry:gem-cut-normal-" + kv.Key))
                               ?? KnownItem(new AssetLocation("canjewelry:gem-rough-normal-" + kv.Key));
                if (gemItem == null) continue;
                gems.Add((kv.Key, GemName(kv.Key), new ItemStack(gemItem), kv.Value));
            }

            foreach (var gem in gems.OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase))
            {
                var g = gem;
                entries.Add(new Entry
                {
                    Id = "g:" + g.Type, Label = g.Name, Icon = g.Stack,
                    Fill = p => GemPage(p, g.Name, g.Stack, g.Stats)
                });
            }
            return entries;
        }

        private void GemPage(Page p, string name, ItemStack stack, IEnumerable<string> stats)
        {
            var cfg = canjewelry.config;
            p.Title(name, stack);
            if (stats == null || cfg == null) return;
            p.Line(G("gems-base-values"), ColHint);

            foreach (string stat in stats)
            {
                p.Header(StatName(stat));
                if (LowerIsBetter.Contains(stat)) p.Line(G("lower-is-better"), ColHint);
                if (!cfg.BuffAttributesDict.TryGetValue(stat, out var attributes)) continue;

                var cells = new List<string>();
                for (int tier = 1; tier <= 3; tier++)
                {
                    string value = BuffValueRange(stat, attributes.MainStatValueRange, tier);
                    if (value != null) cells.Add(TierTag(tier) + "  " + value);
                }
                if (cells.Count > 0) p.Row(string.Join("      ", cells));

                if (attributes.PossibleSecondaryStats == null || attributes.PossibleSecondaryStats.Count == 0) continue;

                // A rolled secondary pays out from its own entry, in its own units.
                p.Line(G("gems-secondary"), ColHint);
                foreach (string secondary in attributes.PossibleSecondaryStats)
                {
                    string span = cfg.BuffAttributesDict.TryGetValue(secondary, out var own) ? BuffSpan(secondary, own.SecondaryStatValueRange) : null;
                    p.Row("   " + VtmlEscape(StatName(secondary)) + (span == null ? "" : "   " + CANVtml.Color(span, ColHint)));
                }
            }
        }

        // ── cutting styles ───────────────────────────────────────────────────────

        private List<Entry> CuttingEntries()
        {
            Entry Cut(string code) => new Entry
            {
                Id = code, Label = G("cut-" + code + "-title"),
                Fill = p =>
                {
                    p.Title(G("cut-" + code + "-title"));
                    p.Body(G("cut-" + code + "-desc"));
                }
            };

            return new List<Entry>
            {
                Cut("round"),
                Cut("baguette"),
                Cut("pear"),
                new Entry
                {
                    Id = "sizes", Label = G("section-gem-size-reminder"),
                    Fill = p => SizesPage(p, G("section-gem-size-reminder"))
                }
            };
        }

        // ── panning ──────────────────────────────────────────────────────────────

        // Matches "@(ore|crystalizedore)-{quality}-{ore}-.*" keys of the panning table.
        private static readonly Regex PanKeyRegex = new Regex(@"^@\([^)]+\)-(\w+)-(.+?)-\.\*$", RegexOptions.Compiled);
        private static readonly string[] QualityOrder = { "bountiful", "rich", "medium", "poor" };

        private List<Entry> PanningEntries()
        {
            var entries = new List<Entry>
            {
                new Entry
                {
                    Id = "about", Label = G("entry-about"),
                    Fill = p => { p.Title(G("tab-panning").Trim()); p.Body(G("panning-intro")); }
                }
            };

            var drops = canjewelry.config?.panningDrops;
            if (drops == null || drops.Count == 0) return entries;

            var byOre = new Dictionary<string, Dictionary<string, utils.CANPanningDrop[]>>(StringComparer.OrdinalIgnoreCase);
            var special = new List<KeyValuePair<string, utils.CANPanningDrop[]>>();

            foreach (var kv in drops)
            {
                Match m = PanKeyRegex.Match(kv.Key);
                if (!m.Success)
                {
                    special.Add(kv);
                    continue;
                }
                string oreName = m.Groups[2].Value;
                if (!byOre.TryGetValue(oreName, out var qualities))
                {
                    byOre[oreName] = qualities = new Dictionary<string, utils.CANPanningDrop[]>(StringComparer.OrdinalIgnoreCase);
                }
                qualities[m.Groups[1].Value] = kv.Value;
            }

            foreach (var ore in byOre.OrderBy(o => OreName(o.Key), StringComparer.OrdinalIgnoreCase))
            {
                // An ore whose every drop was filtered out is left out whole.
                var rows = new List<(string Quality, utils.CANPanningDrop[] Drops)>();
                foreach (string quality in QualityOrder)
                {
                    if (!ore.Value.TryGetValue(quality, out var qualityDrops) || !AnyKnownDrop(qualityDrops)) continue;
                    rows.Add((quality, qualityDrops));
                }
                if (rows.Count == 0) continue;

                string name = OreName(ore.Key);
                ItemStack icon = OreIcon(ore.Key);
                entries.Add(new Entry
                {
                    Id = "o:" + ore.Key, Label = name, Icon = icon,
                    Fill = p =>
                    {
                        p.Title(name, icon);
                        foreach (var row in rows)
                        {
                            p.Header(PanningQualityName(row.Quality));
                            DropRows(p, row.Drops);
                        }
                    }
                });
            }

            foreach (var kv in special)
            {
                var drop = kv;
                if (!AnyKnownDrop(drop.Value)) continue;
                ItemStack source = SourceStack(drop.Key);
                string name = source?.GetName() ?? drop.Key.TrimStart('@');
                entries.Add(new Entry
                {
                    Id = "s:" + drop.Key, Label = name, Icon = source,
                    Fill = p => { p.Title(name, source); DropRows(p, drop.Value); }
                });
            }

            return entries;
        }

        private bool AnyKnownDrop(utils.CANPanningDrop[] drops)
            => drops != null && drops.Any(d => d?.Code != null && KnownItem(d.Code) != null);

        // A world once run with a since-removed mod keeps its items as IsMissing placeholders under the same code.
        private Item KnownItem(AssetLocation code)
        {
            Item item = capi.World.GetItem(code);
            return item != null && !item.IsMissing ? item : null;
        }

        /// <summary>
        /// Icon for the ore material. What actually goes into the pan is the chunk item, not the
        /// ore block, so items are looked up first and the block is only a fallback for ores that
        /// have no chunk of their own.
        /// </summary>
        private ItemStack OreIcon(string ore)
        {
            Item[] chunks = capi.World.SearchItems(new AssetLocation("game:ore-*-" + ore + "-*"));
            if (chunks != null && chunks.Length > 0) return new ItemStack(chunks[0]);

            Item[] nuggets = capi.World.SearchItems(new AssetLocation("game:nugget-" + ore));
            if (nuggets != null && nuggets.Length > 0) return new ItemStack(nuggets[0]);

            Block[] blocks = capi.World.SearchBlocks(new AssetLocation("game:ore-rich-" + ore + "-*"));
            if (blocks == null || blocks.Length == 0) blocks = capi.World.SearchBlocks(new AssetLocation("game:ore-poor-" + ore + "-*"));
            return blocks != null && blocks.Length > 0 ? new ItemStack(blocks[0]) : null;
        }

        // A panning key that is not an ore pattern names a block or an item ("game:stone-suevite").
        private ItemStack SourceStack(string key)
        {
            if (string.IsNullOrEmpty(key) || key.StartsWith("@")) return null;
            var code = new AssetLocation(key);
            Block block = capi.World.GetBlock(code);
            if (block != null && block.Id != 0 && !block.IsMissing) return new ItemStack(block);
            Item item = KnownItem(code);
            return item != null ? new ItemStack(item) : null;
        }

        private void DropRows(Page p, utils.CANPanningDrop[] drops)
        {
            foreach (var drop in drops)
            {
                if (drop?.Code == null) continue;
                Item item = KnownItem(drop.Code);
                if (item == null) continue;

                var stack = new ItemStack(item);
                p.Icon(stack, 24, 4);
                p.Row(VtmlEscape(stack.GetName()) + "   " + CANVtml.Color(FormatChance(drop), ColHint));
            }
        }

        // ── carving & care ───────────────────────────────────────────────────────

        /// <summary>
        /// Carving, luster and tarnish, with the numbers read from the config so the guide says
        /// what the server actually does. Carving is told only when carved pieces exist: the pieces
        /// come from a content mod, the core only carries the mechanics.
        /// </summary>
        private List<Entry> CraftsEntries()
        {
            var cfg = canjewelry.config;
            var entries = new List<Entry>();

            Item fang = KnownItem(new AssetLocation("canjewelry:cancarving-fang"));
            if (fang != null)
            {
                // A carved piece takes its texture from its material; without one the icon is black.
                var fangStack = new ItemStack(fang);
                fangStack.Attributes.SetString(CANJWConstants.PIECE_MATERIAL, "game:bone");
                fangStack.Attributes.SetString(CANJWConstants.PIECE_TEXTURE, "game:block/creature/bone");
                fangStack.Attributes.SetFloat(CANJWConstants.LUSTER, 1f);
                entries.Add(new Entry
                {
                    Id = "carving", Label = G("carving-title"), Icon = fangStack,
                    Fill = p => { p.Title(G("carving-title"), fangStack); p.Body(G("carving-body")); }
                });

                float LusterAt(int stage) => utils.CANCarving.LusterAfterStage(cfg?.Carving, stage);
                entries.Add(new Entry
                {
                    Id = "luster", Label = G("luster-title"),
                    Fill = p =>
                    {
                        p.Title(G("luster-title"));
                        p.Body(Lang.Get("canjewelry:guide-luster-body",
                            (int)Math.Round(LusterAt(1) * 100), (int)Math.Round(LusterAt(2) * 100),
                            cfg?.grinderStage1Counter ?? 10, cfg?.grinderStage2Counter ?? 20,
                            (int)Math.Round((cfg?.Carving?.LusterBuffMin ?? 0.85f) * 100)));
                    }
                });
            }

            entries.Add(new Entry
            {
                Id = "tarnish", Label = G("tarnish-title"),
                Fill = p =>
                {
                    p.Title(G("tarnish-title"));
                    var tarnish = cfg?.Tarnish;
                    if (tarnish == null || !tarnish.Enabled)
                    {
                        p.Body(G("tarnish-off"));
                        return;
                    }
                    p.Body(Lang.Get("canjewelry:guide-tarnish-body", (int)Math.Round(tarnish.MaxBuffPenalty * 100)), false);
                    foreach (var kv in (tarnish.DaysToFullByMetal ?? new Dictionary<string, float>()).Where(kv => kv.Value > 0).OrderBy(kv => kv.Value))
                    {
                        p.Line(Lang.Get("canjewelry:guide-tarnish-row", LangOr("game:material-" + kv.Key, kv.Key).Trim(), kv.Value), "#C8C8C8");
                    }
                    p.Gap();
                    p.Body(G("tarnish-others"));
                    p.Body(G("tarnish-cloth"));
                }
            });
            return entries;
        }

        // ── formatting helpers ───────────────────────────────────────────────────

        // Guide text comes from lang files and may legitimately contain angle brackets, which
        // vtml would otherwise read as markup.
        private static string VtmlEscape(string text) => text?.Replace("<", "&lt;").Replace(">", "&gt;") ?? "";

        private static string FormatTiers(int[] tiers) => tiers == null ? "" : string.Join(", ", tiers);

        // Buff names in lang carry their tooltip colour; the guide shows them plain and capitalized.
        private static string StatName(string stat)
        {
            // Lang.Get falls back to English; HasTranslation would only check the current language.
            string key = "canjewelry:buff-name-" + stat;
            string value = Lang.Get(key);
            return Capitalize(value != key ? CANVtml.Strip(value).Trim().TrimEnd(':', ' ') : stat);
        }

        /// <summary>"+3%" or "+3% – +4.5%" for one tier; null when the config has no range for it.</summary>
        private static string BuffValueRange(string stat, Dictionary<int, float[]> ranges, int tier)
        {
            if (ranges == null || !ranges.TryGetValue(tier, out float[] r) || r == null || r.Length == 0) return null;
            return Span(stat, r[0], r[r.Length - 1]);
        }

        /// <summary>From the lowest tier's first value to the highest tier's last; null when there is no range.</summary>
        private static string BuffSpan(string stat, Dictionary<int, float[]> ranges)
        {
            var tiers = ranges?.Where(kv => kv.Value != null && kv.Value.Length > 0).OrderBy(kv => kv.Key).ToList();
            if (tiers == null || tiers.Count == 0) return null;
            float[] last = tiers[tiers.Count - 1].Value;
            return Span(stat, tiers[0].Value[0], last[last.Length - 1]);
        }

        private static string Span(string stat, float lo, float hi)
            => lo == hi ? CANBuffText.Value(stat, lo) : CANBuffText.Value(stat, lo) + " – " + CANBuffText.Value(stat, hi);

        private static string FormatChance(utils.CANPanningDrop drop)
            => Math.Round((drop.Chance?.avg ?? 0) * 100f, 1).ToString(CultureInfo.InvariantCulture) + "%";

        /// <summary>"1.6–2.5 ct, the socket holds up to 2.5 ct": the weights of a cut size and what its socket tier holds.</summary>
        private static string CaratsOfSize(Config.GemCaratsConfig cfg, int size)
        {
            if (cfg == null) return "";
            float lo = cfg.BucketBounds.TryGetValue(size - 1, out float below) ? below + cfg.Step : cfg.Step;
            float hi = cfg.BucketBounds.TryGetValue(size, out float above) ? above : cfg.MaxCutCarats;
            return Lang.Get("canjewelry:guide-carats-range", cb.CANGemAppraisalCB.FormatCarats(lo), cb.CANGemAppraisalCB.FormatCarats(hi),
                cb.CANGemAppraisalCB.FormatCarats(utils.CANGemAppraisal.SocketCapacity(cfg, size)));
        }

        // The jewelry's own carat limit as the game applies it (its type's cancaratbudget, else the
        // config); null when there is none or limits are off.
        private static float? BudgetOf(ItemStack stack)
            => stack == null ? (float?)null : utils.CANGemAppraisal.BudgetOf(canjewelry.config?.GemCarats, stack);

        private static void BudgetLine(Page p, ItemStack stack)
        {
            float? budget = BudgetOf(stack);
            if (budget != null) p.Line(Lang.Get("canjewelry:guide-budget", cb.CANGemAppraisalCB.FormatCarats(budget.Value)), ColHint);
        }

        private string TierMetals(int tier) => tierMetals.TryGetValue(tier, out string s) ? s : "?";
        private string TierSize(int tier) => tierSizes.TryGetValue(tier, out string s) ? s : "?";

        private void LoadTierMetals()
        {
            var levels = canjewelry.config?.LevelOfSocketByType;
            if (levels == null) return;

            // Lower case: the names stand inside sentences ("socket: copper / tin bronze").
            var byTier = new Dictionary<int, List<string>>();
            foreach (var kv in levels)
            {
                int dash = kv.Key.LastIndexOf('-');
                string metal = dash >= 0 ? kv.Key.Substring(dash + 1) : kv.Key;
                if (!byTier.TryGetValue(kv.Value, out var list)) byTier[kv.Value] = list = new List<string>();
                list.Add(Decapitalize(LangOr("game:material-" + metal, metal).Trim()));
            }
            foreach (var kv in byTier) tierMetals[kv.Key] = string.Join(" / ", kv.Value);
        }

        private void LoadTierSizes()
        {
            foreach (Item item in capi.World.SearchItems(new AssetLocation("canjewelry:gem-rough-*")))
            {
                if (item?.Attributes == null) continue;
                int tier = item.Attributes[CANJWConstants.GEM_TIER].AsInt(0);
                if (tier <= 0 || tierSizes.ContainsKey(tier)) continue;

                string quality = item.Variant?["quality"];
                if (quality == null) continue;
                tierSizes[tier] = LangOr("canjewelry:gemsize-" + quality, quality);
            }
        }

        private static string G(string key) => Lang.Get("canjewelry:guide-" + key);

        private static string GemName(string gemType) => LangOr("canjewelry:gem-name-" + gemType, gemType);
        private static string OreName(string ore) => LangOr("canjewelry:ore-name-" + ore, ore);
        private static string PanningQualityName(string quality) => LangOr("canjewelry:panning-quality-" + quality, quality);

        /// <summary>Translation for the key, or the capitalized fallback when there is none.</summary>
        private static string LangOr(string key, string fallback)
        {
            string value = Lang.Get(key);
            return value == key ? Capitalize(fallback) : value;
        }

        private static string PrettyItemLabel(string itemCode)
        {
            int colon = itemCode.IndexOf(':');
            string domain = colon >= 0 ? itemCode.Substring(0, colon) : "canjewelry";
            string path = colon >= 0 ? itemCode.Substring(colon + 1) : itemCode;
            string baseKey = path.Split('-')[0];

            string key = domain + ":itemname-" + baseKey;
            string value = Lang.Get(key);
            if (!string.IsNullOrWhiteSpace(value) && value != key) return Capitalize(value.Trim());

            return Capitalize(baseKey.StartsWith("can") ? baseKey.Substring(3) : baseKey);
        }

        // A rule's value is a metal (rings, coronets) or a design (brooches, torcs): the design's
        // item name when there is one ("itemname-canbrooch-quatrefoil"), else the metal's.
        private static string VariantLabel(string itemCode, string value)
        {
            if (value == "*") return G("variant-other");
            int colon = itemCode.IndexOf(':');
            string domain = colon >= 0 ? itemCode.Substring(0, colon) : "canjewelry";
            string design = domain + ":itemname-" + ItemKey(itemCode) + "-" + value;
            string designName = Lang.Get(design);
            if (designName != design) return designName;
            return LangOr("game:material-" + value, value).Trim();
        }

        private static string ItemKey(string itemCode)
        {
            int colon = itemCode.IndexOf(':');
            string path = colon >= 0 ? itemCode.Substring(colon + 1) : itemCode;
            return path.Split('-')[0];
        }

        private static string Capitalize(string s) =>
            string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);

        private static string Decapitalize(string s) =>
            string.IsNullOrEmpty(s) ? s : char.ToLowerInvariant(s[0]) + s.Substring(1);
    }
}

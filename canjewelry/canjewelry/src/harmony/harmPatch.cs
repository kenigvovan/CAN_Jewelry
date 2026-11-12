using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using Cairo;
using canjewelry.src.be;
using canjewelry.src.cb;
using canjewelry.src.CB;
using canjewelry.src.eb;
using canjewelry.src.gui;
using canjewelry.src.render;
using canjewelry.src.utils;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;
using Vintagestory.GameContent;
using Vintagestory.Server;

namespace canjewelry.src.harmony
{
    public class harmPatch
    {
        /***
          
         Comment were mostly written after some time after code was added, so at some points I had to guess what I meant before or rewrite some too hideous parts.
         Enter at your own risk.
         
         ***/

        //Active slot item can have canecrusted attribute and buffs player, so we need to know when he change holding item

        /*
        
         Catch active slot changed, also it catches moment when active change and we also flip slots. At that moment try_flip patch called as well
        
         */
        public static void Postfix_TriggerAfterActiveSlotChanged(CoreServerEventManager __instance, IServerPlayer player,
            int fromSlot,
            int toSlot)
        {
            if(player.Entity.HasBehavior<CANGemBuffAffected>())
            {
                player.Entity.GetBehavior<CANGemBuffAffected>().OnActiveSlotSwapped(player, fromSlot, toSlot);
            }
        }
        /*
        
         Used in transplier Transpiler_ComposeSlotOverlays_Add_Socket_Overlays_Not_Draw_ItemDamage for GuiElementItemSlotGridBase.ComposeSlotOverlays()
         to draw color rhombus
        
         */
        public static void addSocketsOverlaysNotDrawItemDamage(ElementBounds[] slotBounds, int slotIndex, ItemSlot slot, LoadedTexture[] slotQuantityTextures, ImageSurface textSurface, Context context)
        {
            var unsSlotSize = GuiElementPassiveItemSlot.unscaledSlotSize;
            if(textSurface == null)
            {
                textSurface = new ImageSurface(0, (int)slotBounds[slotIndex].InnerWidth, (int)slotBounds[slotIndex].InnerHeight);
                context = new Context(textSurface);
            }
            
            ITreeAttribute encrustTree = slot.Itemstack.Attributes.GetTreeAttribute(CANJWConstants.ITEM_ENCRUSTED_STRING);
            if (encrustTree == null)
            {
                return;
            }

            for (int i = 0; i < EncrustableCB.GetMaxAmountSockets(slot.Itemstack); i++)
            {
                
                ITreeAttribute socketSlot = encrustTree.GetTreeAttribute("slot" + i.ToString());
                if (socketSlot == null || string.IsNullOrEmpty(socketSlot.GetString(CANJWConstants.GEM_TYPE_IN_SOCKET)))
                {
                    continue;
                }

                if(!canjewelry.gems_textures.TryGetValue(socketSlot.GetString(CANJWConstants.GEM_TYPE_IN_SOCKET), out string assetPath))
                {
                    continue;
                }
                AssetLocation asset = canjewelry.capi.Assets.TryGet(assetPath + ".png")?.Location;
                /*AssetLocation asset = canjewelry.capi.Assets.TryGet("game:textures/block/stone/gem/" + socketSlot.GetString("gemtype") + ".png")?.Location;*/
                /*if (canjewelry.capi.Assets.TryGet("game:textures/block/stone/gem/" + socketSlot.GetString("gemtype") + ".png") == null)
                {
                    asset = canjewelry.capi.Assets.TryGet("game:textures/item/resource/ungraded/" + socketSlot.GetString("gemtype") + ".png")?.Location;
                }*/



                if (asset == null) { continue; }
                var socketSurface = GuiElement.getImageSurfaceFromAsset(canjewelry.capi, asset, 255);

                double tr = unsSlotSize / 4;
                
                context.NewPath();
                
                context.LineTo((int)GuiElement.scaled(0), (int)GuiElement.scaled(unsSlotSize / 8) + i * (int)GuiElement.scaled(tr));
                context.LineTo((int)GuiElement.scaled(unsSlotSize / 8), (int)GuiElement.scaled(0) + i * (int)GuiElement.scaled(tr));
                context.LineTo((int)GuiElement.scaled(unsSlotSize / 4), (int)GuiElement.scaled(unsSlotSize/ 8) + i * (int)GuiElement.scaled(tr));
                context.LineTo((int)GuiElement.scaled(unsSlotSize / 8), (int)GuiElement.scaled(unsSlotSize / 4) + i * (int)GuiElement.scaled(tr));
               
                context.ClosePath();
                
                context.SetSourceSurface(socketSurface, 0, (int)tr * i);

                context.FillPreserve();
                socketSurface.Dispose();
            }
            canjewelry.capi.Gui.LoadOrUpdateCairoTexture(textSurface, true, ref slotQuantityTextures[slotIndex]);
            context.Dispose();
            textSurface.Dispose();
            return;
        }
       
        public static MethodInfo GetItemStackFromItemSlot = typeof(ItemSlot).GetMethod("get_Itemstack");
        public static MethodInfo GetAttributesFromItemStack = typeof(ItemStack).GetMethod("get_Attributes");
        public static MethodInfo HasAttributeITreeAttribute = typeof(ITreeAttribute).GetMethod("HasAttribute");

        public static FieldInfo ElementBoundsSlotGrid = typeof(GuiElementItemSlotGridBase).GetField("SlotBounds");
        
        public static FieldInfo slotQuantityTexturesSlotGrid = typeof(GuiElementItemSlotGridBase).GetField("slotQuantityTextures");
        
        public static IEnumerable<CodeInstruction> Transpiler_ComposeSlotOverlays_Add_Socket_Overlays_Not_Draw_ItemDamage(IEnumerable<CodeInstruction> instructions, ILGenerator il)
        {
            bool found = false;
            bool foundSec = false;
            var codes = new List<CodeInstruction>(instructions);
            var proxyMethod = AccessTools.Method(typeof(harmPatch), "addSocketsOverlaysNotDrawItemDamage");
            Label returnLabelNoAttribute = il.DefineLabel();
            Label returnLabelNoAttribute2 = il.DefineLabel();
            for (int i = 0; i < codes.Count; i++)
            {
 
                if (!found && 
                        codes[i].opcode == OpCodes.Ldc_I4_1 && codes[i + 1].opcode == OpCodes.Ret && codes[i + 2].opcode == OpCodes.Ldc_I4_0 && codes[i - 1].opcode == OpCodes.Stelem_Ref)
                    {
                        yield return new CodeInstruction(OpCodes.Ldarg_1);
                        yield return new CodeInstruction(OpCodes.Callvirt, GetItemStackFromItemSlot);
                        yield return new CodeInstruction(OpCodes.Callvirt, GetAttributesFromItemStack);
                        yield return new CodeInstruction(OpCodes.Ldstr, CANJWConstants.ITEM_ENCRUSTED_STRING);
                        yield return new CodeInstruction(OpCodes.Callvirt, HasAttributeITreeAttribute);
                        yield return new CodeInstruction(OpCodes.Brfalse_S, returnLabelNoAttribute);

                   
                        yield return new CodeInstruction(OpCodes.Ldarg_0);
                        yield return new CodeInstruction(OpCodes.Ldfld, ElementBoundsSlotGrid);
                        yield return new CodeInstruction(OpCodes.Ldarg_3);
                        yield return new CodeInstruction(OpCodes.Ldarg_1);
                        yield return new CodeInstruction(OpCodes.Ldarg_0);
                        yield return new CodeInstruction(OpCodes.Ldfld, slotQuantityTexturesSlotGrid);
                        yield return new CodeInstruction(OpCodes.Ldloc_1);
                        yield return new CodeInstruction(OpCodes.Ldloc_2);
                        yield return new CodeInstruction(OpCodes.Call, proxyMethod);
                        yield return new CodeInstruction(OpCodes.Ldc_I4_1);
                        yield return new CodeInstruction(OpCodes.Ret);
                        codes[i].labels.Add(returnLabelNoAttribute);
                        found = true;
                    }

                if (!foundSec &&
                        codes[i].opcode == OpCodes.Ldloc_2 && codes[i + 1].opcode == OpCodes.Callvirt && codes[i + 2].opcode == OpCodes.Ldloc_1 && codes[i - 1].opcode == OpCodes.Call)
                {
                    yield return new CodeInstruction(OpCodes.Ldarg_1);
                    yield return new CodeInstruction(OpCodes.Callvirt, GetItemStackFromItemSlot);
                    yield return new CodeInstruction(OpCodes.Callvirt, GetAttributesFromItemStack);
                    yield return new CodeInstruction(OpCodes.Ldstr, CANJWConstants.ITEM_ENCRUSTED_STRING);
                    yield return new CodeInstruction(OpCodes.Callvirt, HasAttributeITreeAttribute);
                    yield return new CodeInstruction(OpCodes.Brfalse_S, returnLabelNoAttribute2);

                    yield return new CodeInstruction(OpCodes.Ldarg_0);
                    yield return new CodeInstruction(OpCodes.Ldfld, ElementBoundsSlotGrid);
                    yield return new CodeInstruction(OpCodes.Ldarg_3);
                    yield return new CodeInstruction(OpCodes.Ldarg_1);
                    yield return new CodeInstruction(OpCodes.Ldarg_0);
                    yield return new CodeInstruction(OpCodes.Ldfld, slotQuantityTexturesSlotGrid);
                    yield return new CodeInstruction(OpCodes.Ldloc_1);
                    yield return new CodeInstruction(OpCodes.Ldloc_2);
                    yield return new CodeInstruction(OpCodes.Call, proxyMethod);
                    yield return new CodeInstruction(OpCodes.Ldc_I4_1);
                    yield return new CodeInstruction(OpCodes.Ret);
                    codes[i].labels.Add(returnLabelNoAttribute2);
                    foundSec = true;
                }
                yield return codes[i];
            }
        }

        // Every material variant of a wearable shares the single handbook page it gets
        public static void Postfix_PageCodeForStack(ItemStack stack, ref string __result)
        {
            if (stack?.Collectible is items.CANItemWearable wearable)
            {
                __result = wearable.HandbookPageCode;
            }
        }

        public static void Postfix_GetHeldItemInfo(CollectibleObject __instance, ItemSlot inSlot,
        StringBuilder dsc,
        IWorldAccessor world,
        bool withDebugInfo)
        {
            ItemStack itemstack = inSlot.Itemstack;
            if (itemstack.Attributes.HasAttribute(CANJWConstants.LUSTER))
            {
                dsc.AppendLine(Lang.Get("canjewelry:item-luster", (int)Math.Round(itemstack.Attributes.GetFloat(CANJWConstants.LUSTER) * 100)));
            }
            ITreeAttribute polishing = CANCarving.IsPolishable(itemstack) ? itemstack.Attributes.GetTreeAttribute(CANJWConstants.GRIND_LAYER_INFO) : null;
            if (polishing != null)
            {
                dsc.AppendLine(Lang.Get("canjewelry:grinding-process-stage", polishing.GetInt(CANJWConstants.GRIND_TYPE)));
                dsc.AppendLine(Lang.Get("canjewelry:grinding-process-percent", string.Format("{0:0}", (20 - polishing.GetInt(CANJWConstants.GRIND_COUNTER)) / 20.0 * 100)));
            }
            if (!itemstack.Attributes.HasAttribute(CANJWConstants.ITEM_ENCRUSTED_STRING))
            {
                // No sockets yet: still say how much the piece will take, from its type (a ring's
                // cancaratbudget) or the config, so a fresh piece is not silent about it.
                float? emptyBudget = CANGemAppraisal.BudgetOf(canjewelry.config.GemCarats, itemstack);
                if (emptyBudget != null)
                {
                    dsc.AppendLine(Lang.Get("canjewelry:item-carve-budget", CANGemAppraisalCB.FormatCarats(emptyBudget.Value)));
                }
            }
            if (itemstack.Attributes.HasAttribute(CANJWConstants.ITEM_ENCRUSTED_STRING))
            {
                ITreeAttribute tree = itemstack.Attributes.GetTreeAttribute(CANJWConstants.ITEM_ENCRUSTED_STRING);
                int maxSocketsNumber = EncrustableCB.GetMaxAmountSockets(itemstack);
                int canHaveNsocketsMore = maxSocketsNumber - tree.GetInt(CANJWConstants.SOCKET_ADDED_NUMBER);
                if (canHaveNsocketsMore > 0)
                {
                    dsc.Append(Lang.Get("canjewelry:item-can-have-n-sockets", canHaveNsocketsMore)).Append("\n");
                }
                var caratsCfg = canjewelry.config.GemCarats;
                float? budget = CANGemAppraisal.BudgetOf(caratsCfg, itemstack);
                if (budget != null)
                {
                    float used = CANGemAppraisal.CaratsInSockets(caratsCfg, itemstack, -1);
                    float free = Math.Max(0, budget.Value - used);
                    dsc.Append(Lang.Get("canjewelry:item-carat-budget-free",
                        CANGemAppraisalCB.FormatCarats(used),
                        CANGemAppraisalCB.FormatCarats(budget.Value),
                        CANGemAppraisalCB.FormatCarats(free))).Append("\n");

                    // The heaviest gem that goes in right now: the free budget, but no more than the
                    // largest empty socket holds. Only by carats - in tier mode a socket has no weight.
                    if (free > 0 && caratsCfg != null && caratsCfg.CapacityByCarats)
                    {
                        float largestEmpty = 0;
                        for (int i = 0; i < tree.GetInt(CANJWConstants.SOCKET_ADDED_NUMBER); i++)
                        {
                            ITreeAttribute socket = tree.GetTreeAttribute("slot" + i);
                            if (socket == null || !string.IsNullOrEmpty(socket.GetString(CANJWConstants.GEM_TYPE_IN_SOCKET, ""))) continue;
                            largestEmpty = Math.Max(largestEmpty, CANGemAppraisal.SocketCapacity(caratsCfg, socket.GetAsInt(CANJWConstants.ADDED_SOCKET_TYPE)));
                        }
                        if (largestEmpty > 0)
                        {
                            dsc.Append(Lang.Get("canjewelry:item-carat-fits",
                                CANGemAppraisalCB.FormatCarats(Math.Min(free, largestEmpty)))).Append("\n");
                        }
                    }
                }
                if (!canjewelry.config.TurnOffBuffs)
                {
                    for (int i = 0; i < maxSocketsNumber; i++)
                    {
                        var treeSlot = tree.GetTreeAttribute("slot" + i);
                        if (treeSlot == null)
                        {
                            continue;
                        }
                        // The tier line in the colour of its tier.
                        int socketTier = treeSlot.GetAsInt(CANJWConstants.ADDED_SOCKET_TYPE);
                        string tierText = Lang.Get("canjewelry:item-socket-tier", socketTier);
                        // The capacity goes after the coloured tier, in the tooltip's own colour:
                        // in a dark tier colour it could not be read.
                        string capacityText = "";
                        if (caratsCfg != null && caratsCfg.CapacityByCarats)
                        {
                            string capacity = CANGemAppraisalCB.FormatCarats(CANGemAppraisal.SocketCapacity(caratsCfg, socketTier));
                            capacityText = treeSlot.GetString(CANJWConstants.GEM_TYPE_IN_SOCKET, "") != ""
                                ? Lang.Get("canjewelry:socket-capacity-filled", CANGemAppraisalCB.FormatCarats(
                                    CANGemSize.GetCutCarats(treeSlot, treeSlot.GetInt(CANJWConstants.ENCRUSTED_GEM_SIZE), caratsCfg)), capacity)
                                : Lang.Get("canjewelry:socket-capacity", capacity);
                        }

                        dsc.Append(CANVtml.Color(tierText, CANVtml.TierColor(socketTier)));
                        dsc.Append(capacityText).Append("\n");
                        if (treeSlot.GetString(CANJWConstants.GEM_TYPE_IN_SOCKET) != "")
                        {
                            CANGemAppraisalCB.AppendCutInfo(dsc, treeSlot);
                            if (treeSlot.HasAttribute(CANJWConstants.GEM_ATTRIBUTE_BUFF))
                            {
                                if (treeSlot.GetString(CANJWConstants.GEM_ATTRIBUTE_BUFF).Equals(CANBuffText.FlatBuff))
                                {
                                    dsc.Append(Lang.Get("canjewelry:socket-has-attribute", i, treeSlot.GetFloat(CANJWConstants.GEM_ATTRIBUTE_BUFF_VALUE))).Append(CANBuffText.Name(treeSlot.GetString(CANJWConstants.GEM_ATTRIBUTE_BUFF)));
                                }
                                else
                                {
                                    dsc.Append(Lang.Get("canjewelry:socket-has-attribute-percent", i, treeSlot.GetFloat(CANJWConstants.GEM_ATTRIBUTE_BUFF_VALUE) * 100)).Append(CANBuffText.Name(treeSlot.GetString(CANJWConstants.GEM_ATTRIBUTE_BUFF)));
                                }
                                dsc.AppendLine();
                            }
                            else
                            {
                                string[] buffNames = (treeSlot[CANJWConstants.ENCRUSTABLE_BUFFS_NAMES] as StringArrayAttribute)?.value;
                                float[] buffValues = (treeSlot[CANJWConstants.ENCRUSTABLE_BUFFS_VALUES] as FloatArrayAttribute)?.value;
                                if (buffNames == null || buffValues == null) continue;

                                for (int j = 0; j < buffNames.Length && j < buffValues.Length; j++)
                                {
                                    if (buffNames[j].Equals(CANBuffText.FlatBuff))
                                    {
                                        dsc.Append(CANBuffText.Name(buffNames[j])).Append(" +" + buffValues[j].ToString());
                                        dsc.AppendLine();
                                    }
                                    else
                                    {
                                        if (canjewelry.config.gems_buffs.TryGetValue(buffNames[j], out var buffValuesDict))
                                        {
                                            dsc.Append(CANBuffText.Name(buffNames[j]));
                                            dsc.Append(buffValues[j] * 100 > 0 ? " +" + Math.Round(buffValues[j] * 100, 3) + "%" : " " + Math.Round(buffValues[j] * 100, 3) + "%");
                                            dsc.AppendLine();
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }
            //if item has cutom variant handling or just normal canhavenumbersocket parameter, just print it in item's info
            else if(itemstack.ItemAttributes != null && 
                (itemstack.ItemAttributes.KeyExists(CANJWConstants.CAN_CUSTOM_VARIANTS) ||
                itemstack.ItemAttributes.KeyExists(CANJWConstants.SOCKETS_NUMBER_STRING)))
            {
                int maxSocketsNumber = EncrustableCB.GetMaxAmountSockets(itemstack);
                if (maxSocketsNumber > 0)
                {
                    dsc.AppendLine(Lang.Get("canjewelry:item-can-have-n-sockets", maxSocketsNumber));
                }
            }
        }
        public static void Postfix_CollectibleObject_GetMaxDurability(ref int __result, ItemStack itemstack)
        {
            if(itemstack != null)
            {
                ITreeAttribute tree = itemstack.Attributes.GetTreeAttribute(CANJWConstants.ITEM_ENCRUSTED_STRING);
                if(tree == null)
                {
                    return;
                }

                float valueOrDefault = tree.TryGetFloat(CANJWConstants.CANDURABILITY_STRING).GetValueOrDefault();
                if (valueOrDefault > 0f && __result > 1)
                {
                    __result = (int)(__result * (1f + valueOrDefault));
                }
            }
        }
        /// <summary>
        /// Drops some of the gems of a piece that just broke, each with the configured chance.
        /// Server only. The transpiler on DamageItem this used to hang off stopped matching once the
        /// game moved the slot clearing into DestroyItem, and the side check let it run only on the
        /// client - gems never dropped.
        /// </summary>
        public static void Prefix_CollectibleObject_DestroyItem(IWorldAccessor world, Entity byEntity, ItemSlot itemSlot)
        {
            if (world?.Side != EnumAppSide.Server) return;
            TryDropGems(world, byEntity, itemSlot);
        }

        public static void TryDropGems(IWorldAccessor world, Entity byEntity, ItemSlot itemslot)
        {
            ItemStack jewelry = itemslot?.Itemstack;
            ITreeAttribute tree = jewelry?.Attributes?.GetTreeAttribute(CANJWConstants.ITEM_ENCRUSTED_STRING);
            float chance = canjewelry.config?.chance_gem_drop_on_item_broken ?? 0;
            if (byEntity == null || tree == null || chance <= 0) return;

            int sockets = EncrustableCB.GetMaxAmountSockets(jewelry);
            for (int i = 0; i < sockets; i++)
            {
                if (world.Rand.NextDouble() > chance) continue;

                // Built like an extracted gem: own cut gem tree, grinding progress, and the
                // wasExtracted taint so a dropped gem earns no encrust XP again.
                ItemStack gem = CANGemSize.BuildCutGemFromSocket(world, tree.GetTreeAttribute("slot" + i));
                if (gem == null) continue;

                gem.Attributes.SetBool("wasExtracted", true);
                world.SpawnItemEntity(gem, byEntity.Pos.XYZ.Clone().Add(0.5f, 0.25f, 0.5f));
            }
        }

        public static void Postfix_CharacterSystem_StartClientSide(CharacterSystem __instance, ICoreClientAPI api, GuiDialogCharacterBase ___charDlg)
        {
            int lastIndex = ___charDlg.Tabs.Count;
            ___charDlg.Tabs.Add(new GuiTab()
            {
                Name = Lang.Get("canjewelry:stats-tab-name"),
                DataInt = ___charDlg.Tabs.Count
            });
            ___charDlg.RenderTabHandlers.Add(new Action<GuiComposer>(composeStatsTab));

            characterDialog = ___charDlg;
            // Only the local config is known this early; the server's value corrects it on sync.
            ApplyAdditionalJewelryTabVisibility();
        }

        private static GuiDialogCharacterBase characterDialog;

        // The dialog belongs to the game's client; holding it past mod unload keeps it alive.
        internal static void ForgetCharacterDialog() => characterDialog = null;

        // The colour the game gives the clothing slots an item fits (GuiDialogCharacter.HighlightSlots).
        private const string FittingSlotColor = "#5fbed4";

        /// <summary>
        /// Lights up the extra jewelry slots the item on the mouse, or under it, would go into - the
        /// same rule and colour the dialog uses for its own clothing slots. The slot grid reads the
        /// colour as it draws, so nothing needs recomposing.
        /// </summary>
        public static void Postfix_GuiDialogCharacter_HighlightSlots()
        {
            IPlayer player = canjewelry.capi?.World?.Player;
            IInventory inv = player == null ? null : canjewelry.GetAdditionalJewelryInventory(player);
            if (inv == null) return;

            ItemSlot mouseSlot = player.InventoryManager.MouseItemSlot;
            ItemSlot target = mouseSlot.Empty ? (player.InventoryManager.CurrentHoveredSlot ?? mouseSlot) : mouseSlot;
            foreach (ItemSlot slot in inv)
            {
                slot.HexBackgroundColor = target?.Itemstack != null && slot.CanHold(target) ? FittingSlotColor : null;
            }
        }

        // One instance, so the tab can be found again among the handlers by reference.
        private static readonly Action<GuiComposer> additionalJewelryTabHandler = composeAdditionalJewelryTab;

        /// <summary>
        /// Adds or removes the extra jewelry tab to match the config. The dialog picks a tab's
        /// handler by <see cref="GuiTab.DataInt"/>, so after a removal every tab is renumbered to its
        /// position to keep tabs and handlers lined up.
        /// </summary>
        internal static void ApplyAdditionalJewelryTabVisibility()
        {
            GuiDialogCharacterBase dlg = characterDialog;
            if (dlg == null) return;

            int index = dlg.RenderTabHandlers.IndexOf(additionalJewelryTabHandler);
            bool wanted = canjewelry.AdditionalJewelrySlotsEnabled;
            if (wanted == (index >= 0)) return;

            // The open dialog's current tab could point past the end once one is gone.
            if (dlg.IsOpened()) dlg.TryClose();

            if (wanted)
            {
                dlg.Tabs.Add(new GuiTab() { Name = Lang.Get("canjewelry:additionaljewelry-tab-name") });
                dlg.RenderTabHandlers.Add(additionalJewelryTabHandler);
            }
            else if (index < dlg.Tabs.Count)
            {
                dlg.Tabs.RemoveAt(index);
                dlg.RenderTabHandlers.RemoveAt(index);
            }

            for (int i = 0; i < dlg.Tabs.Count; i++) dlg.Tabs[i].DataInt = i;
        }
        /// <summary>
        /// Adds the gems of worn gear to the wearer's shape, right after the game has stepped the
        /// gear itself into it.
        ///
        /// <para>There is no hook for this: a collectible can supply its own worn shape through
        /// IWearableShapeSupplier, but only by implementing it on the item class, which is no help
        /// for armour that belongs to the game or to somebody else's mod. This is the one place
        /// where the gear shape of any item passes through, with the wearer's shape in hand.</para>
        /// </summary>
        public static void Postfix_EntityBehaviorContainer_addGearToShape(Shape __result, ICoreAPI api,
            Entity optionalTargetEntity, ITextureAtlasAPI targetAtlas, ItemStack stack, IAttachableToEntity iatta,
            string slotCode, string shapePathForLogging, IDictionary<string, CompositeTexture> collectedTextures)
        {
            if (__result == null || stack == null || iatta == null) return;

            try
            {
                // Same prefix the gear elements were renamed with, or the gems would be parented to
                // an element name that is not in the shape.
                string texturePrefixCode = iatta.GetTexturePrefixCode(stack);
                JsonObject attributes = optionalTargetEntity?.Properties?.Attributes;
                if (attributes != null && attributes["useSlotPrefix"].AsBool(false))
                {
                    texturePrefixCode = texturePrefixCode != null ? texturePrefixCode + "-" + slotCode : slotCode;
                }

                CANGemEntityShape.AddGems(api, targetAtlas, __result, stack, collectedTextures, texturePrefixCode,
                    shapePathForLogging);
            }
            catch (Exception e)
            {
                // A gem is decoration; a throw here would cost the wearer their whole model.
                api?.Logger.Error("[canjewelry] could not add gems to the worn shape of {0}: {1}",
                    stack.Collectible?.Code, e);
            }
        }

        public static void Postfix_ItemChisel_OnHeldAttackStart(ItemChisel __instance, ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel, ref EnumHandHandling handling)
        {
            if (blockSel != null)
            {
                BlockEntity be = byEntity.World.BlockAccessor.GetBlockEntity(blockSel.Position);
                BlockEntityGemCuttingTable bea = be as BlockEntityGemCuttingTable;
                if (bea == null)
                {
                    return;
                }
                if (byEntity.World.Side == EnumAppSide.Client)
                {
                    bea.OnUseOver((byEntity as EntityPlayer).Player, blockSel.SelectionBoxIndex);
                    handling = EnumHandHandling.PreventDefault;
                }
            }
        }
        // Stats where less is better: a drop there is good news.
        private static readonly HashSet<string> LowerIsBetterStats = new() { "hungerrate", "armorDurabilityLoss", "armorWalkSpeedAffectedness" };

        /// <summary>
        /// The stats that differ from neutral, as name and change: "+5%" for a multiplier (neutral
        /// 1), "+3" for a flat sum (neutral 0). The raw blended value ("1.0499999") said little.
        /// </summary>
        private static List<(string Name, string Value, bool Good)> GetPlayerStatChanges()
        {
            var rows = new List<(string Name, string Value, bool Good)>();
            var player = canjewelry.capi.World.Player;
            ITreeAttribute stats = player.Entity.WatchedAttributes.GetTreeAttribute("stats");
            if (stats == null) return rows;

            foreach (string key in canjewelry.config.buffs_to_show_gui)
            {
                if (!stats.HasAttribute(key)) continue;
                var stat = player.Entity.Stats[key];
                bool flat = stat.BlendType == EnumStatBlendType.FlatSum;
                float change = stat.GetBlended() - (flat ? 0f : 1f);
                if (Math.Abs(change) < 0.0005f) continue;

                string value = flat
                    ? (change > 0 ? "+" : "") + Math.Round(change, 1).ToString("0.#")
                    : (change > 0 ? "+" : "") + Math.Round(change * 100, 1).ToString("0.#") + "%";
                bool good = LowerIsBetterStats.Contains(key) ? change < 0 : change > 0;
                // Lang names carry VTML font tags; static text would print them verbatim.
                string name = CANVtml.Strip(CANBuffText.Name(key));
                rows.Add((name, value, good));
            }
            rows.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
            return rows;
        }

        private static void composeStatsTab(GuiComposer compo)
        {
            var mainBounds = ElementBounds.Fixed(0.0, 35.0, 355.0, 250);
            mainBounds.Alignment = EnumDialogArea.LeftTop;
            int insetDepth = 3;
            int insetWidth = (int)mainBounds.fixedWidth;
            int insetHeight = (int)mainBounds.fixedHeight;
            int rowHeight = 22;

            //compo.AddRichtext("hello", CairoFont.WhiteDetailText().WithLineHeightMultiplier(1.15).WithFontSize(16), mainBounds);

            ElementBounds insetBounds = ElementBounds.Fixed(0, GuiStyle.TitleBarHeight, insetWidth, insetHeight);
            ElementBounds scrollbarBounds = insetBounds.RightCopy().WithFixedWidth(20);
            ElementBounds clipBounds = insetBounds.ForkContainingChild(GuiStyle.HalfPadding, GuiStyle.HalfPadding, GuiStyle.HalfPadding, GuiStyle.HalfPadding);
            ElementBounds containerBounds = insetBounds.ForkContainingChild(GuiStyle.HalfPadding, GuiStyle.HalfPadding, GuiStyle.HalfPadding, GuiStyle.HalfPadding);
            ElementBounds containerRowBounds = ElementBounds.Fixed(0, 0, insetWidth, rowHeight);

            compo.BeginChildElements(mainBounds)
               .AddInset(insetBounds, insetDepth)
                    .BeginClip(clipBounds)
                        .AddContainer(containerBounds, "scroll-content")
                    .EndClip()
                    .AddVerticalScrollbar((value)  =>
                    {
                        ElementBounds bounds = compo.GetContainer("scroll-content").Bounds;
                        bounds.fixedY = 5 - value;
                        bounds.CalcWorldBounds();
                    }, scrollbarBounds, "scrollbar")
            .EndChildElements();
            GuiElementContainer scrollArea = compo.GetContainer("scroll-content");
            var rows = GetPlayerStatChanges();
            CairoFont nameFont = CairoFont.WhiteDetailText().WithFontSize(16);
            const int valueWidth = 90;
            if (rows.Count == 0)
            {
                scrollArea.Add(new GuiElementStaticText(compo.Api, Lang.Get("canjewelry:stats-none"), EnumTextOrientation.Left,
                    containerRowBounds.FlatCopy(), nameFont));
            }
            foreach (var row in rows)
            {
                ElementBounds nameBounds = containerRowBounds.FlatCopy().WithFixedWidth(insetWidth - valueWidth - 20);
                ElementBounds valueBounds = containerRowBounds.FlatCopy().WithFixedWidth(valueWidth).WithFixedX(insetWidth - valueWidth - 20);
                scrollArea.Add(new GuiElementStaticText(compo.Api, row.Name, EnumTextOrientation.Left, nameBounds, nameFont));
                CairoFont valueFont = CairoFont.WhiteDetailText().WithFontSize(16)
                    .WithColor(row.Good ? new double[] { 0.55, 0.88, 0.55, 1 } : new double[] { 1, 0.45, 0.4, 1 });
                scrollArea.Add(new GuiElementStaticText(compo.Api, row.Value, EnumTextOrientation.Right, valueBounds, valueFont));
                containerRowBounds = containerRowBounds.BelowCopy();
            }
            compo.Compose();

            // After composing dialog, need to set the scrolling area heights to enable scroll behavior
            float scrollVisibleHeight = (float)clipBounds.fixedHeight;
            float scrollTotalHeight = rowHeight * Math.Max(1, rows.Count);
            compo.GetScrollbar("scrollbar").SetHeights(scrollVisibleHeight, scrollTotalHeight);

            return;
        }
        // Five columns, four rows: the tab has a fixed height, seven rows of three ran past it.
        // Left outer, left inner, middle of the body, right inner, right outer.
        private static readonly inventories.EnumCharacterAdditionalJewelryDressType?[][] AdditionalJewelryRows =
        {
            new inventories.EnumCharacterAdditionalJewelryDressType?[] { inventories.EnumCharacterAdditionalJewelryDressType.LeftEarrings, inventories.EnumCharacterAdditionalJewelryDressType.LeftEye, inventories.EnumCharacterAdditionalJewelryDressType.Hair, inventories.EnumCharacterAdditionalJewelryDressType.RightEye, inventories.EnumCharacterAdditionalJewelryDressType.RightEarrings },
            new inventories.EnumCharacterAdditionalJewelryDressType?[] { inventories.EnumCharacterAdditionalJewelryDressType.LeftArm, null, inventories.EnumCharacterAdditionalJewelryDressType.Forehead, null, inventories.EnumCharacterAdditionalJewelryDressType.RightArm },
            new inventories.EnumCharacterAdditionalJewelryDressType?[] { inventories.EnumCharacterAdditionalJewelryDressType.LeftWrist, inventories.EnumCharacterAdditionalJewelryDressType.LeftPalm, inventories.EnumCharacterAdditionalJewelryDressType.Nose, inventories.EnumCharacterAdditionalJewelryDressType.RightPalm, inventories.EnumCharacterAdditionalJewelryDressType.RightWrist },
            new inventories.EnumCharacterAdditionalJewelryDressType?[] { inventories.EnumCharacterAdditionalJewelryDressType.LeftFoot, inventories.EnumCharacterAdditionalJewelryDressType.LeftAnkle, inventories.EnumCharacterAdditionalJewelryDressType.LowerTorso, inventories.EnumCharacterAdditionalJewelryDressType.RightAnkle, inventories.EnumCharacterAdditionalJewelryDressType.RightFoot },
        };

        private static void composeAdditionalJewelryTab(GuiComposer compo)
        {
            IInventory inv = canjewelry.GetAdditionalJewelryInventory(canjewelry.capi.World.Player);
            // The slot grid dereferences the inventory while composing.
            if (inv == null)
            {
                compo.Compose();
                return;
            }

            const double slotSize = 51, columnWidth = 71, labelHeight = 16, top = 36;
            bool Shown(inventories.EnumCharacterAdditionalJewelryDressType? type)
                => type != null && (int)type.Value < inv.Count;

            void AddSlot(inventories.EnumCharacterAdditionalJewelryDressType type, int column, double y)
            {
                int id = (int)type;
                double x = column * columnWidth;
                compo.AddItemSlotGrid(inv, new Action<object>(SendInvPacket), 1, new[] { id },
                    ElementBounds.Fixed(x + (columnWidth - slotSize) / 2, y, slotSize, slotSize), "canjewelryslot" + id);
                // Own font per label: auto sizing shrinks it to fit the narrow column.
                CairoFont font = CairoFont.WhiteDetailText().WithFontSize(11).WithOrientation(EnumTextOrientation.Center);
                compo.AddStaticTextAutoFontSize(Lang.Get("canjewelry:extraslot-" + type), font,
                    ElementBounds.Fixed(x, y + slotSize + 1, columnWidth, labelHeight));
            }

            double rowY = top;
            foreach (var row in AdditionalJewelryRows)
            {
                if (!row.Any(Shown)) continue;
                for (int column = 0; column < row.Length; column++)
                {
                    if (Shown(row[column])) AddSlot(row[column].Value, column, rowY);
                }
                rowY += slotSize + labelHeight + 4;
            }
            compo.Compose();
        }
        protected static void SendInvPacket(object packet)
        {
            canjewelry.capi.Network.SendPacketClient(packet);
        }
        public static IEnumerable<CodeInstruction> Transpiler_ServerWorldPlayerData_ToPacketForOtherPlayers(IEnumerable<CodeInstruction> instructions, ILGenerator il)
        {
            bool found = false;
            bool foundSec = false;
            var codes = new List<CodeInstruction>(instructions);
            
            Label returnLabelContinue = il.DefineLabel();

            for (int i = 0; i < codes.Count; i++)
            {

                if (!found &&
                        codes[i].opcode == OpCodes.Ldloc_S && codes[i + 1].opcode == OpCodes.Callvirt && codes[i + 2].opcode == OpCodes.Ldstr && codes[i - 1].opcode == OpCodes.Brtrue_S)
                {
                    if(codes[i + 2].operand as string == GlobalConstants.backpackInvClassName)
                    {
                        yield return new CodeInstruction(OpCodes.Ldloc_S, codes[i].operand);
                        yield return new CodeInstruction(OpCodes.Callvirt, codes[i + 1].operand);
                        yield return new CodeInstruction(OpCodes.Ldstr, canjewelry.AdditionalJewelryInventory);
                        yield return new CodeInstruction(OpCodes.Call, codes[i + 3].operand);
                        yield return new CodeInstruction(OpCodes.Brtrue_S, returnLabelContinue);
                        found = true;
                    }                
                }

                if (!foundSec &&
                       codes[i].opcode == OpCodes.Ldloc_0 && codes[i + 1].opcode == OpCodes.Ldloc_S && codes[i + 2].opcode == OpCodes.Castclass && codes[i - 1].opcode == OpCodes.Brfalse_S)
                {
                    codes[i].labels.Add(returnLabelContinue);
                    foundSec = true;
                }

                yield return codes[i];
            }
        }
    }
}

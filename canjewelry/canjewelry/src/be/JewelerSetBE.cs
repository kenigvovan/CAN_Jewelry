using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using canjewelry.src.CB;
using canjewelry.src.gui;
using canjewelry.src.inventories;
using canjewelry.src.items;
using canjewelry.src.items.resource;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace canjewelry.src.jewelry
{
    public class JewelerSetBE : BlockEntityOpenableContainer
    {
        public InventoryJewelerSet inventory;
        private ICoreClientAPI capi;
        private ICoreServerAPI sapi;
        GuiDialogJewelerSet renameGui;
        public override InventoryBase Inventory => this.inventory;
        public override string InventoryClassName => "canjewelerset";
        public JewelerSetBE()
        {
            this.inventory = new InventoryJewelerSet((string)null, (ICoreAPI)null);
            this.inventory.Pos = this.Pos;

            this.inventory.OnInventoryClosed += new OnInventoryClosedDelegate(this.OnJewelerSetClosed);
            this.inventory.OnInventoryOpened += new OnInventoryOpenedDelegate(this.OnInvOpened);
            this.inventory.SlotModified +=
            (int slotId) => {

                if (this.inventory.Slots[slotId].Empty)
                {
                    return;
                }
                ItemStack workStack = this.inventory.Slots[(int)slotId].Itemstack;
                if (workStack.Attributes == null)
                {
                    return;
                }
                if (workStack.Attributes.HasAttribute(CANJWConstants.CUT_GEM_TREE))
                {
                    return;
                }

                // The gem input slots are 1 to 4, one per socket: the dialog sends "1 + socket number"
                // and the inventory accepts cut gems in exactly that band. This used to stop at 3,
                // so a gem put into the fourth slot never had a cut rolled for it at all.
                if (slotId >= 1 && slotId <= 4)
                {
                    if (workStack.Item is not CANCutGemItem)
                    {
                        return;
                    }

                    // The cut and the buff values behind it are rolled, so only the server may do it:
                    // rolling on both sides gave the player a cut and a buff that the next sync
                    // replaced with the server's own. Used to be rolled here and again in a
                    // server-only handler of Initialize, with a second Random of its own.
                    if (this.Api?.Side != EnumAppSide.Server)
                    {
                        return;
                    }

                    string newCuttingType = canjewelry.config.CuttingAttributesDict.Keys.ToArray().Shuffle(Config.rand).FirstOrDefault(CANJWConstants.CUTTING_ROUND);
                    ITreeAttribute tree = new TreeAttribute();
                    tree.SetString(CANJWConstants.CUTTING_TYPE, newCuttingType);
                    workStack.Attributes[CANJWConstants.CUT_GEM_TREE] = tree;
                    EncrustableCB.ApplyCuttingBuff(workStack);
                    this.inventory[slotId].MarkDirty();
                    return;
                }
                else if (slotId == 0)
                {
                    ITreeAttribute tree = workStack.Attributes.GetTreeAttribute(CANJWConstants.ITEM_ENCRUSTED_STRING);
                    if (tree == null)
                    {
                        return;
                    }
                    // Migrate legacy single-buff attributes to the new array form.
                    // Skip sockets that lack either attribute (partial data) but keep migrating the rest.
                    for (int i = 0; i < EncrustableCB.GetMaxAmountSockets(workStack); i++)
                    {
                        ITreeAttribute socketSlot = tree.GetTreeAttribute("slot" + i);
                        if (socketSlot == null)
                        {
                            continue;
                        }
                        if (!socketSlot.HasAttribute(CANJWConstants.GEM_ATTRIBUTE_BUFF_VALUE) || !socketSlot.HasAttribute(CANJWConstants.GEM_ATTRIBUTE_BUFF))
                        {
                            continue;
                        }
                        float currValue = socketSlot.GetFloat(CANJWConstants.GEM_ATTRIBUTE_BUFF_VALUE);
                        string currBuffName = socketSlot.GetString(CANJWConstants.GEM_ATTRIBUTE_BUFF);

                        socketSlot[CANJWConstants.ENCRUSTABLE_BUFFS_NAMES] = new StringArrayAttribute(new string[] { currBuffName });
                        socketSlot[CANJWConstants.ENCRUSTABLE_BUFFS_VALUES] = new FloatArrayAttribute(new float[] { currValue });
                        socketSlot.RemoveAttribute(CANJWConstants.GEM_ATTRIBUTE_BUFF_VALUE);
                        socketSlot.RemoveAttribute(CANJWConstants.GEM_ATTRIBUTE_BUFF);
                    }


                }
            };
        }
        public override void Initialize(ICoreAPI api)
        {
            base.Initialize(api);
            if (api.Side == EnumAppSide.Server)
                this.sapi = api as ICoreServerAPI;
            else
                this.capi = api as ICoreClientAPI;
            this.inventory.LateInitialize("canjewelerset-" + this.Pos.X.ToString() + "/" + this.Pos.Y.ToString() + "/" + this.Pos.Z.ToString(), api);
            this.inventory.Pos = this.Pos;
            // The handler that used to sit here rolled the cut for slot 1 a second time, with a
            // Random of its own; the one registered in the constructor covers slots 1 to 3 and is
            // now server-only, which is what this one was for.
            foreach (var it in this.inventory)
            {
                this.inventory[0].MaxSlotStackSize = 1;
            }

            this.inventory.SlotModified += (int num) => {
                if (this.inventory.Api.Side == EnumAppSide.Client)
                {
                    // The dialog is not immediate mode: its composer has to be rebuilt for the
                    // change to show up.
                    renameGui?.SetupDialog();
                }
            };

            this.MarkDirty(true);
        }
        public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor worldForResolving)
        {
            base.FromTreeAttributes(tree, worldForResolving);
            this.inventory.FromTreeAttributes(tree.GetTreeAttribute("inventory"));
            if (this.Api == null)
                return;
            this.inventory.AfterBlocksLoaded(this.Api.World);
            if (this.Api.Side != EnumAppSide.Client)
                return;
        }
        public override void ToTreeAttributes(ITreeAttribute tree)
        {
            base.ToTreeAttributes(tree);
            ITreeAttribute tree1 = (ITreeAttribute)new TreeAttribute();
            this.inventory.ToTreeAttributes(tree1);
            tree["inventory"] = (IAttribute)tree1;
        }
        public override void OnReceivedServerPacket(int packetid, byte[] data)
        {
            IClientWorldAccessor clientWorldAccessor = (IClientWorldAccessor)Api.World;
            if (packetid == 5000)
            {
                // The packet acts as a toggle: arriving while a dialog is up closes it.
                if (renameGui != null)
                {
                    CloseDialog();
                    return;
                }

                TreeAttribute treeAttribute = new TreeAttribute();
                string dialogTitle;
                using (MemoryStream input = new MemoryStream(data))
                {
                    BinaryReader binaryReader = new BinaryReader(input);
                    binaryReader.ReadString();
                    dialogTitle = binaryReader.ReadString();
                    binaryReader.ReadByte();   // cols (unused)
                    treeAttribute.FromBytes(binaryReader);
                }

                Inventory.FromTreeAttributes(treeAttribute);
                Inventory.ResolveBlocksOrItems();

                renameGui = new GuiDialogJewelerSet(dialogTitle, inventory, Pos, capi);
                renameGui.SetupDialog();
                renameGui.TryOpen();
            }

            if (packetid == 1001)
            {
                clientWorldAccessor.Player.InventoryManager.CloseInventory(Inventory);
                CloseDialog();
            }
        }

        // Clears the field before closing: TryClose() re-enters through
        // OnJewelerSetClosed(), which would otherwise dispose the dialog twice.
        private void CloseDialog()
        {
            GuiDialogJewelerSet dialog = renameGui;
            renameGui = null;

            if (dialog == null) return;

            dialog.TryClose();
            dialog.Dispose();
        }
        /// <summary>The gem input slot of one socket, and the socket item slot of one socket.</summary>
        private const int FirstGemSlot = 1;
        private const int FirstSocketSlot = 5;

        /// <summary>How many sockets the set works with, and so how wide each band of slots is.</summary>
        private const int SocketBandSize = 4;

        /// <summary>
        /// The socket a packet is about, or -1 when the number on the wire is not one of ours. The
        /// dialog sends a socket index and the inventory slot it belongs to; the slot is derived
        /// here instead of being taken on trust, since a hand written packet is free to name any
        /// slot at all - including the piece of jewelry in slot 0, or one out of range, which the
        /// inventory answers with null rather than an exception.
        /// </summary>
        private static int ReadSocketNumber(byte[] data, out int socketNumber)
        {
            socketNumber = -1;
            if (data == null) return -1;

            TreeAttribute tree = new TreeAttribute();
            using (MemoryStream ms = new MemoryStream(data))
            using (BinaryReader reader = new BinaryReader(ms))
            {
                tree.FromBytes(reader);
            }

            int socket = tree.GetInt("selectedSocketSlot");
            if (socket < 0 || socket >= SocketBandSize) return -1;

            socketNumber = socket;
            return socket;
        }

        /// <summary>
        /// Whether this player is allowed to act on the set at all: the inventory has to be open for
        /// them, which only happens through <see cref="OnPlayerRightClick"/> on a block they reached.
        /// Without this any client could socket, encrust or inscribe another player's set from
        /// anywhere in the loaded world, since packet ids of 1000 and up bypass InvNetworkUtil.
        /// </summary>
        private bool MayOperate(IPlayer player)
        {
            if (player?.InventoryManager == null) return false;

            return this.inventory.HasOpened(player);
        }

        public override void OnReceivedClientPacket(IPlayer player, int packetid, byte[] data)
        {
            if (packetid < 1000)
            {
                this.inventory.InvNetworkUtil.HandleClientPacket(player, packetid, data);
                this.Api.World.BlockAccessor.GetChunkAtBlockPos(this.Pos).MarkModified();
            }
            else
            {
                // Closing an inventory is the one thing a player may do without having it open.
                if (packetid != 1001 && !MayOperate(player)) return;

                if (packetid == 1001 && player.InventoryManager != null)
                {

                    player.InventoryManager.CloseInventory((IInventory)this.inventory);
                }
                if (packetid == 1004)
                {
                    // Add a socket: the socket item comes from the socket band, never from anywhere
                    // the packet asks for.
                    if (ReadSocketNumber(data, out int socketNumber) < 0) return;

                    EncrustableCB.TryAddSocket(this.inventory, inventory[0],
                        inventory[FirstSocketSlot + socketNumber], socketNumber, player);
                }
                else if (packetid == 1005)
                {
                    // Encrust: the gem comes from the gem band, one slot per socket.
                    if (ReadSocketNumber(data, out int socketNumber) < 0) return;

                    EncrustableCB.TryToEncrustGemsIntoSockets(this.inventory, inventory[0],
                        inventory[FirstGemSlot + socketNumber], socketNumber, player);
                }
                else if (packetid == 1007)
                {
                    // Inscribe: write a permanent text attribute on the jewelry in slot 0.
                    // Companion mods may gate this via OnCanInscribe (e.g. Jeweler.Inscriber perk).
                    // Server also validates length & charset; rejects silently on any failure.
                    if (inventory[0].Empty) return;
                    string text;
                    using (MemoryStream ms = new MemoryStream(data))
                    using (BinaryReader reader = new BinaryReader(ms))
                    {
                        text = reader.ReadString();
                    }
                    string sanitized = EncrustableCB.SanitizeInscription(text);
                    if (sanitized == null) return;
                    if (inventory[0].Itemstack.Attributes.HasAttribute(CANJWConstants.INSCRIPTION)) return;

                    var permitEv = new integration.CanInscribeEvent
                    {
                        Player = player,
                        Jewelry = inventory[0].Itemstack,
                    };
                    canjewelry.Instance?.FireCanInscribe(permitEv);
                    if (!permitEv.Allowed) return;

                    inventory[0].Itemstack.Attributes.SetString(CANJWConstants.INSCRIPTION, sanitized);
                    inventory[0].MarkDirty();
                }
                else if (packetid == 1006)
                {
                    // Extract: pulls a gem out of a specific socket. Output goes to the
                    // matching gem-input slot if empty, otherwise to the player.
                    if (ReadSocketNumber(data, out int socketNumber) < 0) return;

                    EncrustableCB.TryExtractGem(this.inventory, inventory[0],
                        inventory[FirstGemSlot + socketNumber], socketNumber, player);
                }
                else if (packetid == 1008)
                {
                    // Remove socket: pulls an (empty) socket back out and returns the socket item.
                    // Rejected server-side if a gem is still encrusted in that socket.
                    if (ReadSocketNumber(data, out int socketNumber) < 0) return;

                    EncrustableCB.TryExtractSocket(this.inventory, inventory[0],
                        inventory[FirstSocketSlot + socketNumber], socketNumber, player);
                }

            }
        }
        public override bool OnPlayerRightClick(IPlayer byPlayer, BlockSelection blockSel)
        {
            if (this.Api.World is IServerWorldAccessor)
            {
                if (byPlayer.Entity.ServerControls.CtrlKey)
                {
                    if (byPlayer.InventoryManager.ActiveHotbarSlot.Empty)
                    {
                        this.inventory[0].TryPutInto(byPlayer.Entity.World, byPlayer.InventoryManager.ActiveHotbarSlot, 1);
                    }
                    else
                    {
                        byPlayer.InventoryManager.ActiveHotbarSlot.TryPutInto(byPlayer.Entity.World, this.inventory[0], 1);
                    }
                    return true;
                }
                byte[] array;
                using (MemoryStream output = new MemoryStream())
                {
                    BinaryWriter stream = new BinaryWriter((Stream)output);
                    stream.Write("BlockEntityJewelerSet");
                    stream.Write("123");
                    stream.Write((byte)4);
                    TreeAttribute tree = new TreeAttribute();
                    this.inventory.ToTreeAttributes((ITreeAttribute)tree);
                    tree.ToBytes(stream);
                    array = output.ToArray();
                }
         ((ICoreServerAPI)this.Api).Network.SendBlockEntityPacket((IServerPlayer)byPlayer, this.Pos, 5000, array);
                byPlayer.InventoryManager.OpenInventory((IInventory)this.inventory);
            }
            return true;
        }
        private void OnJewelerSetClosed(IPlayer player)
        {
            this.renameGui?.Dispose();
            this.renameGui = null;
        }
        protected virtual void OnInvOpened(IPlayer player) => this.inventory.PutLocked = false;    
    }
}

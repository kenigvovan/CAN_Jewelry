using System;
using System.Collections.Generic;
using System.Linq;
using canjewelry.src.be;
using canjewelry.src.cb;
using canjewelry.src.items;
using canjewelry.src.items.resource;
using canjewelry.src.jewelry;
using canjewelry.src.render;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace canjewelry.src.blocks
{
    public class BlockGemCuttingTable : Block, IHandBookPageCodeProvider
    {
        WorldInteraction[] interactions;

        // Stone, metal and cloth are stack attributes, and the handbook makes a page per creative
        // stack and lists only recipes whose output's attributes all match that page's - a table
        // recipe also names its cloth, which no creative stack has, so none showed at all. They are
        // left out of the comparison, and every table leads to the first creative stack's page.
        private static readonly string[] MaterialAttrs = { "stone", "metal", MatAttr };

        public override bool Satisfies(ItemStack thisStack, ItemStack otherStack)
        {
            if (thisStack?.Collectible != this || otherStack?.Collectible != this) return base.Satisfies(thisStack, otherStack);
            ITreeAttribute mine = thisStack.Attributes.Clone(), theirs = otherStack.Attributes.Clone();
            foreach (string attr in MaterialAttrs)
            {
                mine.RemoveAttribute(attr);
                theirs.RemoveAttribute(attr);
            }
            return mine.IsSubSetOf(api.World, theirs);
        }

        // The same for Equals, which the handbook's "Ingredient for" uses to drop repeats: without
        // it every stone, metal and cloth a recipe allows was listed as a table of its own. Tables
        // never stack (maxStackSize 1), so two tables of different materials are never merged.
        public override bool Equals(ItemStack thisStack, ItemStack otherStack, params string[] ignoreAttributeSubTrees)
        {
            if (thisStack?.Collectible != this || otherStack?.Collectible != this || MaxStackSize > 1)
            {
                return base.Equals(thisStack, otherStack, ignoreAttributeSubTrees);
            }
            string[] ignored = (ignoreAttributeSubTrees ?? Array.Empty<string>()).Concat(MaterialAttrs).ToArray();
            return base.Equals(thisStack, otherStack, ignored);
        }

        public string HandbookPageCodeForStack(IWorldAccessor world, ItemStack stack)
        {
            ItemStack pageStack = CreativeInventoryStacks?.FirstOrDefault()?.Stacks?.FirstOrDefault()?.ResolvedItemstack;
            return pageStack == null ? null : GuiHandbookItemStackPage.PageCodeForStack(pageStack);
        }

        /// <summary>The table's shape. Its top is at <see cref="BlockEntityGemCuttingTable.TopY"/>.</summary>
        public const string ShapePath = "canjewelry:shapes/block/gemcuttingtable_v2.json";

        /// <summary>
        /// The texture source for one mesh build, with the stone and metal of the table in hand
        /// pointed at their materials. Per call rather than per block: a Block is one object for the
        /// whole world, while this is asked from the render thread and from chunk tesselation alike,
        /// and the dictionary this replaces was a field on that shared object.
        /// </summary>
        private CANTexSource TexSource(ICoreClientAPI capi, string stoneType, string metalType, string matColor)
        {
            var source = new CANTexSource(capi, capi.BlockTextureAtlas, this.Textures,
                "gem cutting table " + this.Code);
            source.Overrides["granite"] = new AssetLocation("game:block/stone/polishedrock/" + stoneType + ".png");
            source.Overrides["iron"] = new AssetLocation("game:block/metal/sheet/" + metalType + "1.png");
            source.Overrides["mat"] = MatTexture(matColor);
            return source;
        }

        /// <summary>
        /// The cloth on the table top, a "mat" attribute set by the recipe from the cloth it was made
        /// with. Tables from before it have none and keep the green they always had.
        /// </summary>
        public const string MatAttr = "mat";
        public const string DefaultMat = "green";

        /// <summary>Plain cloth is "normal" among the game's cloth block textures.</summary>
        public static AssetLocation MatTexture(string color)
            => new AssetLocation("game:block/cloth/basic/" + (string.IsNullOrEmpty(color) ? DefaultMat : color == "plain" ? "normal" : color) + ".png");
        public override void OnLoaded(ICoreAPI api)
        {
            base.OnLoaded(api);
            AddAllTypesToCreativeInventory();
            if (api.Side != EnumAppSide.Client) return;

            // These used to be the anvil's hints - ingots and a hammer - which sent new players
            // trying to smith on a table that only takes rough gems.
            interactions = ObjectCacheUtil.GetOrCreate(api, "canjewelry:gemCuttingTableInteractions", () =>
            {
                List<ItemStack> roughGemStacklist = new List<ItemStack>();
                List<ItemStack> chiselStacklist = new List<ItemStack>();
                List<ItemStack> hammerStacklist = new List<ItemStack>();

                foreach (Item item in api.World.Items)
                {
                    if (item.Code == null) continue;

                    if (item is CANRoughGemItem || CANGemCuttableCB.IsVanillaRoughGem(item)) roughGemStacklist.Add(new ItemStack(item));
                    else if (item is CANItemGemChisel) chiselStacklist.Add(new ItemStack(item));
                    else if (item is ItemHammer) hammerStacklist.Add(new ItemStack(item));
                }

                bool HasWorkItem(BlockSelection bs) =>
                    (api.World.BlockAccessor.GetBlockEntity(bs.Position) as BlockEntityGemCuttingTable)?.WorkItemStack != null;

                return new WorldInteraction[] {
                    new WorldInteraction()
                    {
                        ActionLangCode = "canjewelry:blockhelp-gemcuttingtable-placegem",
                        HotKeyCode = "shift",
                        MouseButton = EnumMouseButton.Right,
                        Itemstacks = roughGemStacklist.ToArray(),
                        GetMatchingStacks = (wi, bs, es) => HasWorkItem(bs) ? null : wi.Itemstacks
                    },
                    new WorldInteraction()
                    {
                        ActionLangCode = "canjewelry:blockhelp-gemcuttingtable-takegem",
                        MouseButton = EnumMouseButton.Right,
                        ShouldApply = (wi, bs, es) => HasWorkItem(bs)
                    },
                    new WorldInteraction()
                    {
                        ActionLangCode = "canjewelry:blockhelp-gemcuttingtable-cut",
                        MouseButton = EnumMouseButton.Left,
                        Itemstacks = chiselStacklist.ToArray(),
                        GetMatchingStacks = (wi, bs, es) => HasWorkItem(bs) ? wi.Itemstacks : null
                    },
                    new WorldInteraction()
                    {
                        ActionLangCode = "blockhelp-anvil-rotateworkitem",
                        MouseButton = EnumMouseButton.Right,
                        Itemstacks = chiselStacklist.ToArray(),
                        GetMatchingStacks = (wi, bs, es) => HasWorkItem(bs) ? wi.Itemstacks : null
                    },
                    new WorldInteraction()
                    {
                        ActionLangCode = "blockhelp-selecttoolmode",
                        HotKeyCode = "toolmodeselect",
                        MouseButton = EnumMouseButton.None,
                        Itemstacks = chiselStacklist.ToArray(),
                        GetMatchingStacks = (wi, bs, es) => HasWorkItem(bs) ? wi.Itemstacks : null
                    },
                    new WorldInteraction()
                    {
                        ActionLangCode = "canjewelry:blockhelp-gemcuttingtable-finish",
                        MouseButton = EnumMouseButton.Right,
                        Itemstacks = hammerStacklist.ToArray(),
                        GetMatchingStacks = (wi, bs, es) => HasWorkItem(bs) ? wi.Itemstacks : null
                    }
                };
            });
        }

        public void AddAllTypesToCreativeInventory()
        {
            List<JsonItemStack> stacks = new List<JsonItemStack>();
            Dictionary<string, string[]> vg = this.Attributes["variantGroups"].AsObject<Dictionary<string, string[]>>(null);

            // One table: the metal, stone and cloth come from the recipe, and every extra stack here
            // was one more identical page in the handbook.
            string[] metals = vg["metal"][..Math.Min(1, vg["metal"].Length)];
            string[] stones = vg["stone"][..Math.Min(1, vg["stone"].Length)];
            foreach (string metal in metals) 
            {
                foreach (string stone in stones)
                {
                    stacks.Add(this.genJstack(string.Format("{{ metal: \"{0}\", stone: \"{1}\"}}", metal, stone)));
                }
            }
            this.CreativeInventoryStacks = new CreativeTabAndStackList[]
            {
                new CreativeTabAndStackList
                {
                    Stacks = stacks.ToArray(),
                    Tabs = new string[]
                    {
                        "general",
                        "canjewelry"
                    }
                }
            };
        }
        private JsonItemStack genJstack(string json)
        {
            JsonItemStack jsonItemStack = new JsonItemStack();
            jsonItemStack.Code = this.Code;
            jsonItemStack.Type = EnumItemClass.Block;
            jsonItemStack.Attributes = new JsonObject(JToken.Parse(json));
            jsonItemStack.Resolve(this.api.World, "gemcuttingtable type", true);
            return jsonItemStack;
        }
        public override void OnDecalTesselation(IWorldAccessor world, MeshData decalMesh, BlockPos pos)
        {
            base.OnDecalTesselation(world, decalMesh, pos);
            BlockEntityGemCuttingTable bect = world.BlockAccessor.GetBlockEntity(pos) as BlockEntityGemCuttingTable;
            if (bect != null)
            {
                decalMesh.Rotate(new Vec3f(0.5f, 0.5f, 0.5f), 0, bect.MeshAngle, 0);
            }
        }

        public override Cuboidf[] GetSelectionBoxes(IBlockAccessor blockAccessor, BlockPos pos)
        {
            BlockEntityGemCuttingTable bea = blockAccessor.GetBlockEntity(pos) as BlockEntityGemCuttingTable;
            if (bea != null)
            {
                Cuboidf[] selectionBoxes = bea.GetSelectionBoxes(blockAccessor, pos);
                selectionBoxes[0] = SelectionBoxes[0];
                return selectionBoxes;
            }

            return base.GetSelectionBoxes(blockAccessor, pos);
        }

        public override Cuboidf[] GetCollisionBoxes(IBlockAccessor blockAccessor, BlockPos pos)
        {
            return GetSelectionBoxes(blockAccessor, pos);
        }

        public override bool DoPartialSelection(IWorldAccessor world, BlockPos pos)
        {
            return true;
        }
        public override bool OnBlockInteractStart(IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel)
        {
            BlockEntityGemCuttingTable bea = world.BlockAccessor.GetBlockEntity(blockSel.Position) as BlockEntityGemCuttingTable;
            if (bea != null)
            {
                if (bea.OnPlayerInteract(world, byPlayer, blockSel))
                {
                    return true;
                }

                return false;
            }

            return base.OnBlockInteractStart(world, byPlayer, blockSel);
        }


        public override WorldInteraction[] GetPlacedBlockInteractionHelp(IWorldAccessor world, BlockSelection selection, IPlayer forPlayer)
        {
            return interactions.Append(base.GetPlacedBlockInteractionHelp(world, selection, forPlayer));
        }

        public override bool DoPlaceBlock(IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel, ItemStack byItemStack)
        {
            bool val = base.DoPlaceBlock(world, byPlayer, blockSel, byItemStack);

            if (val)
            {
                BlockEntityGemCuttingTable bect = world.BlockAccessor.GetBlockEntity(blockSel.Position) as BlockEntityGemCuttingTable;
                if (bect != null)
                {
                    BlockPos targetPos = blockSel.DidOffset ? blockSel.Position.AddCopy(blockSel.Face.Opposite) : blockSel.Position;
                    double dx = byPlayer.Entity.Pos.X - (targetPos.X + blockSel.HitPosition.X);
                    double dz = byPlayer.Entity.Pos.Z - (targetPos.Z + blockSel.HitPosition.Z);
                    float angleHor = (float)Math.Atan2(dx, dz);

                    // Quarter turns only: the table top and the voxel grid on it have to line up.
                    float roundRad = ((int)Math.Round(angleHor / GameMath.PIHALF)) * GameMath.PIHALF;
                    bect.SetMeshAngle(GameMath.Mod(roundRad, 2 * GameMath.PI));
                }
            }

            return val;
        }
        /// <summary>
        /// The table as an item, carrying the stone and metal it was built from. The default drop
        /// has no attributes, so a broken table came back as granite and copper.
        /// </summary>
        private ItemStack StackWithMaterials(IWorldAccessor world, BlockPos pos)
        {
            ItemStack stack = new ItemStack(this);
            if (world.BlockAccessor.GetBlockEntity(pos) is BlockEntityGemCuttingTable be)
            {
                if (be.stoneType != null) stack.Attributes.SetString("stone", be.stoneType);
                if (be.metalType != null) stack.Attributes.SetString("metal", be.metalType);
                if (be.matColor != null && be.matColor != DefaultMat) stack.Attributes.SetString(MatAttr, be.matColor);
            }
            return stack;
        }

        public override ItemStack[] GetDrops(IWorldAccessor world, BlockPos pos, IPlayer byPlayer, float dropQuantityMultiplier = 1)
        {
            return new ItemStack[] { StackWithMaterials(world, pos) };
        }

        public override ItemStack OnPickBlock(IWorldAccessor world, BlockPos pos)
        {
            return StackWithMaterials(world, pos);
        }

        public MeshData GenMesh(ICoreClientAPI capi, Shape shape, ITesselatorAPI tesselator, ITexPositionSource textureSource)
        {
            tesselator ??= capi.Tesselator;
            shape ??= Vintagestory.API.Common.Shape.TryGet(capi, ShapePath);
            if (shape == null) return null;

            tesselator.TesselateShape("gemcuttingtable", shape, out var modeldata, textureSource);
            return modeldata;
        }
        public override void OnBeforeRender(ICoreClientAPI capi, ItemStack itemstack, EnumItemRenderTarget target, ref ItemRenderInfo renderinfo)
        {
            if (itemstack?.Attributes == null) return;

            string stoneType = itemstack.Attributes.GetString("stone", "granite");
            string metalType = itemstack.Attributes.GetString("metal", "copper");
            string matColor = itemstack.Attributes.GetString(MatAttr, DefaultMat);

            // Under our own key: a bare "granitecopper" is a name any other mod could use for its
            // own mesh in the same shared cache.
            string key = HeldMeshPrefix + stoneType + "-" + metalType + "-" + matColor;
            renderinfo.ModelRef = ObjectCacheUtil.GetOrCreate(capi, key, delegate
            {
                Shape shape = Vintagestory.API.Common.Shape.TryGet(capi, ShapePath);
                MeshData meshdata = GenMesh(capi, shape, null, TexSource(capi, stoneType, metalType, matColor));
                return capi.Render.UploadMultiTextureMesh(meshdata);
            });
        }

        private const string HeldMeshPrefix = "canjewelry:gemcuttingtable-";

        public override void OnUnloaded(ICoreAPI api)
        {
            if (api.Side == EnumAppSide.Client) MeshRefLru.DisposeCachedByPrefix(api, HeldMeshPrefix);
            base.OnUnloaded(api);
        }
    }
}

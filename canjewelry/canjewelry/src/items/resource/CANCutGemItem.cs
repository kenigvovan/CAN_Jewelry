using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace canjewelry.src.items.resource
{
    public class CANCutGemItem: Item, IContainedMeshSource
    {
        /// <summary>The cut this gem was given, round until the cutting table says otherwise.</summary>
        private static string CuttingTypeOf(ItemStack stack)
        {
            ITreeAttribute tree = stack?.Attributes?.GetTreeAttribute(CANJWConstants.CUT_GEM_TREE);
            return tree?.GetString(CANJWConstants.CUTTING_TYPE, CANJWConstants.CUTTING_ROUND)
                   ?? CANJWConstants.CUTTING_ROUND;
        }

        /// <summary>
        /// The texture source for one mesh build: this gem's colour, in whichever atlas the mesh is
        /// going into — the item atlas in hand, the block atlas inside a display case.
        /// </summary>
        private render.CANTexSource TexSource(ITextureAtlasAPI atlas)
        {
            string assetPath = render.CANGemAssets.StoredTexturePath(Variant["gemtype"]);

            var source = new render.CANTexSource(api as ICoreClientAPI, atlas, Textures, "cut gem " + Code);
            AssetLocation texture = canjewelry.capi.Assets.TryGet(assetPath + ".png")?.Location;
            if (texture != null) source.Overrides["gem"] = texture;
            return source;
        }

        /// <summary>
        /// The uploaded meshes of cut gems, one per gem and cut, shared by every stack of them.
        /// Named for what it holds rather than for the class this was copied from.
        /// </summary>
        private Dictionary<string, MultiTextureMeshRef> meshrefs
        {
            get
            {
                return ObjectCacheUtil.GetOrCreate(api, "canjewelry:cutGemMeshRefs",
                    () => new Dictionary<string, MultiTextureMeshRef>());
            }
        }

        // Holding the gem to the jewel grinder plays the vanilla grinding-wheel pose.
        public override string GetHeldTpUseAnimation(ItemSlot activeHotbarSlot, Vintagestory.API.Common.Entities.Entity forEntity)
        {
            BlockSelection sel = (forEntity as EntityPlayer)?.BlockSelection;
            if (sel != null && sel.SelectionBoxIndex == 1
                && forEntity.World.BlockAccessor.GetBlockEntity(sel.Position) is jewelry.BEJewelGrinder)
            {
                return "bladegrinding";
            }
            return base.GetHeldTpUseAnimation(activeHotbarSlot, forEntity);
        }

        // Parsed cut shapes by asset path. Concurrent: display cases build meshes off the main thread.
        private static readonly ConcurrentDictionary<string, Shape> shapeCache = new ConcurrentDictionary<string, Shape>();

        public override void OnUnloaded(ICoreAPI api)
        {
            // Gpu meshes, so they have to be handed back. Nothing did that before and the dictionary
            // they sat in was never emptied either.
            if (api is ICoreClientAPI)
            {
                shapeCache.Clear();
                var refs = ObjectCacheUtil.TryGet<Dictionary<string, MultiTextureMeshRef>>(api, "canjewelry:cutGemMeshRefs");
                if (refs != null)
                {
                    foreach (MultiTextureMeshRef meshRef in refs.Values) meshRef?.Dispose();
                    refs.Clear();
                    ObjectCacheUtil.Delete(api, "canjewelry:cutGemMeshRefs");
                }
            }

            base.OnUnloaded(api);
        }
        public MeshData GenMesh(ItemSlot slot, ITextureAtlasAPI targetAtlas, BlockPos atBlockPos)
            => GenMesh(slot?.Itemstack, targetAtlas, atBlockPos);
        public override void OnBeforeRender(ICoreClientAPI capi, ItemStack itemstack, EnumItemRenderTarget target, ref ItemRenderInfo renderinfo)
        {
            if (target == EnumItemRenderTarget.HandTp)
            {
                /* bool sneak = capi.World.Player.Entity.Controls.Sneak;
                 this.curOffY += ((sneak ? 0.4f : this.offY) - this.curOffY) * renderinfo.dt * 8f;
                 renderinfo.Transform.Translation.X = this.curOffY;
                 renderinfo.Transform.Translation.Y = this.curOffY * 1.2f;
                 renderinfo.Transform.Translation.Z = this.curOffY * 1.2f;*/
            }
            // Keyed by what actually makes the mesh different - this gem and its cut - rather than
            // by a counter. The id used to be "however many are in the dictionary, plus one", so
            // every stack ever rendered added an entry that nothing disposed of and nothing reused.
            string key = Code.ToShortString() + "-" + CuttingTypeOf(itemstack);
            if (!meshrefs.TryGetValue(key, out MultiTextureMeshRef modelref) || modelref.Disposed)
            {
                MeshData mesh = GenMesh(itemstack, capi.ItemTextureAtlas, null);
                if (mesh == null)
                {
                    base.OnBeforeRender(capi, itemstack, target, ref renderinfo);
                    return;
                }

                modelref = meshrefs[key] = capi.Render.UploadMultiTextureMesh(mesh);
            }

            renderinfo.ModelRef = modelref;
            base.OnBeforeRender(capi, itemstack, target, ref renderinfo);
            render.CANGemDrawScale.Apply(ref renderinfo, utils.CANGemAppraisal.CutDrawScale(canjewelry.config?.GemCarats,
                itemstack.Attributes.GetTreeAttribute(CANJWConstants.CUT_GEM_TREE), Attributes?[CANJWConstants.GEM_TIER].AsInt(1) ?? 1));
        }
        /// <summary>
        /// The gem as its cut shapes it, textured with its own colour. This and the slot overload
        /// above were two copies of the same body, differing only in how they reached the stack.
        /// </summary>
        public MeshData GenMesh(ItemStack itemstack, ITextureAtlasAPI targetAtlas, BlockPos atBlockPos)
        {
            if (itemstack == null) return null;

            var capi = api as ICoreClientAPI;
            string shapePath = "canjewelry:shapes/item/gem/cut/" + Variant["quality"]
                               + "/gem_" + CuttingTypeOf(itemstack) + ".json";

            // A cut with no shape of its own is a mod or a config naming something that is not
            // there; the gem is then left to be drawn by its own item shape rather than crashing
            // inside the tesselator.
            if (!shapeCache.TryGetValue(shapePath, out Shape shapeCutGem))
            {
                shapeCutGem = capi.Assets.TryGet(shapePath)?.ToObject<Shape>();
                if (shapeCutGem == null)
                {
                    capi.World.Logger.Warning("[canjewelry] cut gem {0}: no shape at {1}", Code, shapePath);
                    return null;
                }
                shapeCache[shapePath] = shapeCutGem;
            }

            capi.Tesselator.TesselateShape("cut gem shape", shapeCutGem, out MeshData meshCutGem,
                TexSource(targetAtlas), null, 0, 0, 0, null, null);
            return meshCutGem;
        }
        public override string GetHeldItemName(ItemStack itemStack)
        {
            string bb = base.GetHeldItemName(itemStack);
            if (itemStack.Attributes.HasAttribute(CANJWConstants.CUT_GEM_TREE))
            {
                ITreeAttribute tree = itemStack.Attributes.GetTreeAttribute(CANJWConstants.CUT_GEM_TREE);
                bb += " [" + Lang.Get("canjewelry:cut-gem-cutting-type-" + tree.GetString(CANJWConstants.CUTTING_TYPE, CANJWConstants.CUTTING_ROUND)) + "]";
                //bb += "[" +  +"]";
            }
            return bb;
        }
        public override void GetHeldItemInfo(ItemSlot inSlot, StringBuilder dsc, IWorldAccessor world, bool withDebugInfo)
        {
            base.GetHeldItemInfo(inSlot, dsc, world, withDebugInfo);
            cb.CANGemAppraisalCB.AppendCutInfo(dsc, inSlot.Itemstack?.Attributes.GetTreeAttribute(CANJWConstants.CUT_GEM_TREE));
            if (!canjewelry.config.TurnOffBuffs)
            {
                ITreeAttribute tree = inSlot.Itemstack.Attributes.GetTreeAttribute(CANJWConstants.CUT_GEM_TREE);
                if (tree != null)
                {
                    // A gem straight from the creative tab or a give command has a tree without buffs.
                    string[] buffNames = (tree[CANJWConstants.ENCRUSTABLE_BUFFS_NAMES] as StringArrayAttribute)?.value ?? new string[0];
                    float[] buffValues = (tree[CANJWConstants.ENCRUSTABLE_BUFFS_VALUES] as FloatArrayAttribute)?.value ?? new float[0];

                    for (int i = 0; i < buffNames.Length && i < buffValues.Length; i++)
                    {
                        if (buffNames[i] == utils.CANBuffText.FlatBuff || canjewelry.config.gems_buffs.ContainsKey(buffNames[i]))
                        {
                            dsc.Append(utils.CANBuffText.Name(buffNames[i])).Append(' ').AppendLine(utils.CANBuffText.Value(buffNames[i], buffValues[i]));
                        }
                    }
                }
                else if (inSlot.Itemstack.Collectible.Attributes.KeyExists(CANJWConstants.GEM_TYPE_TO_BUFF))
                {
                    string buffName = inSlot.Itemstack.Collectible.Attributes[CANJWConstants.GEM_TYPE_TO_BUFF].ToString();
                    string tier = inSlot.Itemstack.Collectible.Attributes[CANJWConstants.GEM_TIER].AsInt().ToString();
                    if (canjewelry.config.gems_buffs.TryGetValue(buffName, out var buffValuesDict)
                        && buffValuesDict.TryGetValue(tier, out float value))
                    {
                        dsc.Append(utils.CANBuffText.Name(buffName)).Append(' ').Append(utils.CANBuffText.Value(buffName, value));
                    }
                }
            }
            ITreeAttribute grindTree = inSlot?.Itemstack?.Attributes.GetTreeAttribute(CANJWConstants.GRIND_LAYER_INFO);
            if (grindTree != null)
            {
                if (grindTree.HasAttribute(CANJWConstants.GRIND_TYPE))
                {
                    dsc.AppendLine(Lang.Get("canjewelry:grinding-process-stage", grindTree.GetInt(CANJWConstants.GRIND_TYPE)));
                }
                if (grindTree.HasAttribute(CANJWConstants.GRIND_COUNTER))
                {
                    dsc.AppendLine(Lang.Get("canjewelry:grinding-process-percent", string.Format("{0:0}", (((20 - grindTree.GetInt(CANJWConstants.GRIND_COUNTER)) / 20.0) * 100)).ToString()));
                }
            }
        }
        /// <summary>
        /// Names the mesh a holder caches for this gem. The cut is read from the gem's own subtree,
        /// where it lives — it used to be read off the root of the stack, where it never is, so the
        /// key was the same string for every cut and one cached mesh served them all.
        /// </summary>
        public string GetMeshCacheKey(ItemSlot slot)
        {
            return Code.ToShortString() + "-" + CuttingTypeOf(slot?.Itemstack);
        }
    }
}

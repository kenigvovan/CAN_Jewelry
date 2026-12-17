using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using canjewelry.src.api;
using canjewelry.src.render;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace canjewelry.src.items
{
    public abstract class CANItemWearable : Item, IContainedMeshSource, ITexPositionSource, IWearableShapeSupplier, IAttachableToEntity
    {
        public static AssetLocation NotVisTexture;

        /// <summary>
        /// What one mesh build needs: atlas, stack textures, tarnish, shape. Kept per thread because
        /// the item is one object for the world while meshes are built on the main and the chunk
        /// tesselation thread at once; subclasses still set it through the members below and pass
        /// the item itself as the texture source.
        /// </summary>
        private sealed class BuildState
        {
            public ITextureAtlasAPI Atlas;
            public Shape TesselatingShape;
            public utils.TarnishTint Tarnish;
            public readonly Dictionary<string, AssetLocation> Textures = new Dictionary<string, AssetLocation>();
        }

        private readonly ThreadLocal<BuildState> buildState = new ThreadLocal<BuildState>(() => new BuildState());

        protected Shape nowTesselatingShape
        {
            get => buildState.Value.TesselatingShape;
            set => buildState.Value.TesselatingShape = value;
        }

        protected ITextureAtlasAPI curAtlas
        {
            get => buildState.Value.Atlas;
            set => buildState.Value.Atlas = value;
        }

        protected ICoreClientAPI capi;
        protected float offY;
        protected float curOffY;
        protected Dictionary<string, AssetLocation> tmpTextures => buildState.Value.Textures;

        public StatModifiers StatModifers;
        public EnumCharacterDressType DressType { get; protected set; }
        public int RequiresBehindSlots { get; set; }
        public virtual Size2i AtlasSize => curAtlas.Size;

        protected abstract string MeshrefsCacheName { get; }

        /// <summary>
        /// Base set the core knows about. Content mods append their own through
        /// CANJewelryRegistry.RegisterMaterialAttributeKeys, and a single itemtype can override
        /// the whole list with the canMaterialAttrKeys attribute.
        /// </summary>
        public static readonly string[] BaseMaterialAttrKeys = { "metal", "loop", "carcassus", "construction" };

        /// <summary>
        /// Material keys for this item, in priority order: itemtype attribute, else the registry
        /// (which already starts with the base set).
        /// </summary>
        protected IReadOnlyList<string> MaterialAttrKeys
        {
            get
            {
                string[] fromJson = Attributes?[CANJewelryAttributes.MaterialAttrKeys]?.AsArray<string>(null);
                if (fromJson != null && fromJson.Length > 0) return fromJson;

                var fromRegistry = CANJewelryRegistry.MaterialAttributeKeys;
                return fromRegistry.Count > 0 ? fromRegistry : BaseMaterialAttrKeys;
            }
        }

        public override string GetHeldItemName(ItemStack itemStack)
        {
            var materialAttrKeys = MaterialAttrKeys;
            string mat = null;
            foreach (string k in materialAttrKeys)
            {
                mat = itemStack.Attributes.GetString(k, null);
                if (mat != null) break;
            }
            if (mat == null)
            {
                var variant = itemStack.Item?.Variant;
                if (variant != null)
                {
                    foreach (string k in materialAttrKeys)
                    {
                        mat = variant[k];
                        if (mat != null) break;
                    }
                }
            }
            mat ??= "steel";
            return Lang.Get("canjewelry:itemname-" + Code.FirstCodePart())
                   + " (" + Lang.Get("game:material-" + mat) + ")";
        }

        // Keyed by the look (GetMeshCacheKey + tarnish + socketed gems), not by an id kept on the
        // stack: setting a gem into the same stack must change its mesh. Bounded, since tarnish
        // and gems make the key space open-ended.
        private const int MeshrefsCapacity = 64;

        protected MeshRefLru meshrefs
            => ObjectCacheUtil.GetOrCreate(api, MeshrefsCacheName, () => new MeshRefLru(MeshrefsCapacity));

        public override void OnUnloaded(ICoreAPI api)
        {
            if (api.Side == EnumAppSide.Client
                && api.ObjectCache.TryGetValue(MeshrefsCacheName, out object cached) && cached is MeshRefLru lru)
            {
                lru.DisposeAll();
                ObjectCacheUtil.Delete(api, MeshrefsCacheName);
            }
            base.OnUnloaded(api);
        }

        public override void OnLoaded(ICoreAPI api)
        {
            base.OnLoaded(api);
            this.curOffY = (this.offY = this.FpHandTransform.Translation.Y);
            this.capi = api as ICoreClientAPI;

            AddAllTypesToCreativeInventory();

            string value = Attributes["clothescategory"].AsString();
            EnumCharacterDressType result = EnumCharacterDressType.Unknown;
            Enum.TryParse<EnumCharacterDressType>(value, ignoreCase: true, out result);
            DressType = result;

            JsonObject jsonObject = Attributes?["statModifiers"];
            if (jsonObject != null && jsonObject.Exists)
            {
                try { StatModifers = jsonObject.AsObject<StatModifiers>(); }
                catch (Exception ex)
                {
                    api.World.Logger.Error("Failed loading statModifiers for item/block {0}. Will ignore. Exception: {1}", Code, ex);
                    StatModifers = null;
                }
            }

            jsonObject = Attributes?["defaultProtLoss"];
            if (jsonObject != null && jsonObject.Exists)
            {
                try { jsonObject.AsObject<ProtectionModifiers>(); }
                catch (Exception ex2)
                {
                    api.World.Logger.Error("Failed loading defaultProtLoss for item/block {0}. Will ignore. Exception: {1}", Code, ex2);
                }
            }
        }

        protected virtual void AddAllTypesToCreativeInventory()
        {
            var vg = this.Attributes["variantGroups"].AsObject<Dictionary<string, string[]>>(null);
            if (vg == null || !vg.TryGetValue("metal", out string[] metals)) return;

            var stacks = new List<JsonItemStack>();
            foreach (string metal in metals)
            {
                stacks.Add(GenJstack(string.Format("{{ metal: \"{0}\"}}", metal)));
            }
            this.CreativeInventoryStacks = new[]
            {
                new CreativeTabAndStackList
                {
                    Stacks = stacks.ToArray(),
                    Tabs = new[] { "general", "items", "canjewelry" }
                }
            };
        }

        /// <summary>
        /// One handbook page per code instead of one per material combination; the creative tab
        /// keeps every variant. Links to any variant land on this page through the page code patch.
        /// </summary>
        public override List<ItemStack> GetHandBookStacks(ICoreClientAPI capi)
        {
            List<ItemStack> stacks = base.GetHandBookStacks(capi);
            if (stacks == null || stacks.Count <= 1) return stacks;
            return new List<ItemStack> { stacks[0] };
        }

        // The handbook page is the first creative stack and lists only recipes whose output
        // satisfies it, so with every metal on one page only the first metal's recipe showed.
        // The materials a recipe fills in - the attributes the creative stacks carry - are left
        // out of the comparison. No recipe asks for jewelry of a given material as an ingredient.
        private HashSet<string> materialAttrs;

        private HashSet<string> MaterialAttrs
        {
            get
            {
                if (materialAttrs != null) return materialAttrs;
                var attrs = new HashSet<string>();
                if (CreativeInventoryStacks == null) return attrs;
                foreach (var tab in CreativeInventoryStacks)
                {
                    foreach (var jstack in tab.Stacks ?? Array.Empty<JsonItemStack>())
                    {
                        if (jstack?.Attributes?.Token is JObject obj)
                        {
                            foreach (var prop in obj.Properties()) attrs.Add(prop.Name);
                        }
                    }
                }
                return materialAttrs = attrs;
            }
        }

        public override bool Satisfies(ItemStack thisStack, ItemStack otherStack)
        {
            if (thisStack?.Collectible != this || otherStack?.Collectible != this || MaterialAttrs.Count == 0)
            {
                return base.Satisfies(thisStack, otherStack);
            }
            ItemStack a = thisStack.Clone(), b = otherStack.Clone();
            foreach (string attr in MaterialAttrs)
            {
                a.Attributes.RemoveAttribute(attr);
                b.Attributes.RemoveAttribute(attr);
            }
            return base.Satisfies(a, b);
        }

        /// <summary>Page code shared by every stack of this item, whatever its attributes.</summary>
        public string HandbookPageCode => "item-" + Code.ToShortString();

        protected virtual string JstackResolveLabel => Code.Path + " type";

        protected JsonItemStack GenJstack(string json)
        {
            var jstack = new JsonItemStack
            {
                Code = this.Code,
                Type = EnumItemClass.Item,
                Attributes = new JsonObject(JToken.Parse(json))
            };
            jstack.Resolve(this.api.World, JstackResolveLabel, true);
            return jstack;
        }

        // Tint of the stack being tesselated, set by PrepareTextures; null when it looks clean.
        protected utils.TarnishTint nowTarnishOverlay
        {
            get => buildState.Value.Tarnish;
            set => buildState.Value.Tarnish = value;
        }

        /// <summary>
        /// Fills tmpTextures for the stack and notes its tarnish tint. Everything that tesselates
        /// with this item as its texture source goes through here, on the thread that tesselates.
        /// </summary>
        protected void PrepareTextures(ItemStack itemstack)
        {
            BuildState state = buildState.Value;
            state.Textures.Clear();
            FillTextureDict(state.Textures, itemstack);
            state.Tarnish = utils.CANTarnish.Overlay(canjewelry.config?.Tarnish, itemstack);
        }

        protected TextureAtlasPosition getOrCreateTexPos(AssetLocation texturePath)
        {
            ICoreClientAPI clientApi = api as ICoreClientAPI;
            BuildState state = buildState.Value;
            if (state.Tarnish != null && utils.CANTarnish.IsMetalTexture(texturePath))
            {
                state.Atlas.GetOrInsertTexture(utils.CANTarnish.Tinted(clientApi, texturePath, state.Tarnish), out _, out var tintedPos, 0.1f);
                if (tintedPos != null) return tintedPos;
            }
            return CANTexSource.GetOrInsert(clientApi, state.Atlas, texturePath, "item " + Code, 0.1f);
        }

        public virtual TextureAtlasPosition this[string textureCode]
        {
            get
            {
                BuildState state = buildState.Value;
                if (state.Textures.TryGetValue(textureCode, out var res))
                    return this.getOrCreateTexPos(res);

                AssetLocation value = null;
                if (textureCode == "metal" && Textures.TryGetValue("metal", out var metalTex))
                    value = metalTex.Base;

                if (Textures.TryGetValue(textureCode, out var value2))
                    value = value2.Baked.BakedName;

                if (value == null && Textures.TryGetValue("all", out value2))
                    value = value2.Baked.BakedName;

                if (value == null)
                    state.TesselatingShape?.Textures?.TryGetValue(textureCode, out value);

                if (value == null)
                {
                    api.World.Logger.Debug("[CANItemWearable] {0}: texture key '{1}' not found, falling back to AssetLocation('{1}')", Code, textureCode);
                    value = new AssetLocation(textureCode);
                }

                return getOrCreateTexPos(value);
            }
        }

        protected abstract void FillTextureDict(Dictionary<string, AssetLocation> dict, ItemStack itemStack);

        /// <summary>
        /// Shape for this stack. Override to pick it from stack attributes instead of the item code.
        /// </summary>
        public virtual CompositeShape GetStackShape(ItemStack stack)
        {
            JsonObject attr = stack.Collectible.Attributes;
            return attr != null && attr["attachShape"].Exists
                ? attr["attachShape"].AsObject<CompositeShape>(null, stack.Collectible.Code.Domain)
                : (stack.Class == EnumItemClass.Item ? stack.Item.Shape : stack.Block.Shape);
        }

        public virtual MeshData genMesh(ICoreClientAPI capi, ItemStack itemstack, ITexPositionSource texSource)
        {
            PrepareTextures(itemstack);
            JsonObject attributes = itemstack.Collectible.Attributes;
            EntityProperties entityType = capi.World.GetEntityType(new AssetLocation(attributes?["wearerEntityCode"].ToString() ?? "player"));
            Shape loadedShape = entityType.Client.LoadedShape;
            AssetLocation @base = entityType.Client.Shape.Base;
            Shape shape = new Shape
            {
                Elements = loadedShape.CloneElements(),
                Animations = loadedShape.CloneAnimations(),
                AnimationsByCrc32 = loadedShape.AnimationsByCrc32,
                JointsById = loadedShape.JointsById,
                TextureWidth = loadedShape.TextureWidth,
                TextureHeight = loadedShape.TextureHeight,
                Textures = null
            };
            MeshData modeldata;
            if (attributes["wearableInvShape"].Exists)
            {
                AssetLocation shapePath = new AssetLocation("shapes/" + attributes["wearableInvShape"]?.ToString() + ".json");
                Shape invShape = Vintagestory.API.Common.Shape.TryGet(capi, shapePath);
                capi.Tesselator.TesselateShape(itemstack.Collectible, invShape, out modeldata);
            }
            else
            {
                CompositeShape compositeShape = GetStackShape(itemstack);
                if (compositeShape == null)
                {
                    capi.World.Logger.Warning("Wearable shape {0} {1} does not define a shape through either the shape property or the attachShape Attribute. Item will be invisible.", itemstack.Class, itemstack.Collectible.Code);
                    return null;
                }

                AssetLocation assetLocation = compositeShape.Base.CopyWithPathPrefixAndAppendixOnce("shapes/", ".json");
                Shape attachedShape = Vintagestory.API.Common.Shape.TryGet(capi, assetLocation);
                if (attachedShape == null)
                {
                    capi.World.Logger.Warning("Wearable shape {0} defined in {1} {2} not found or errored, was supposed to be at {3}. Item will be invisible.", compositeShape.Base, itemstack.Class, itemstack.Collectible.Code, assetLocation);
                    return null;
                }

                PrepareShape(attachedShape, itemstack);
                shape.StepParentShape(attachedShape, assetLocation.ToShortString(), @base.ToShortString(), capi.Logger, delegate { });
                if (compositeShape.Overlays != null)
                {
                    foreach (var overlayShape in compositeShape.Overlays)
                    {
                        Shape overlay = Vintagestory.API.Common.Shape.TryGet(capi, overlayShape.Base.CopyWithPathPrefixAndAppendixOnce("shapes/", ".json"));
                        if (overlay == null)
                            capi.World.Logger.Warning("Wearable shape {0} overlay {4} defined in {1} {2} not found or errored, was supposed to be at {3}. Item will be invisible.", compositeShape.Base, itemstack.Class, itemstack.Collectible.Code, assetLocation, overlayShape.Base);
                        else
                            shape.StepParentShape(overlay, overlayShape.Base.ToShortString(), @base.ToShortString(), capi.Logger, delegate { });
                    }
                }

                nowTesselatingShape = shape;
                capi.Tesselator.TesselateShapeWithJointIds("entity", shape, out modeldata, texSource, new Vec3f());
                nowTesselatingShape = null;
            }

            return modeldata;
        }

        public virtual MeshData GenMesh(ItemSlot slot, ITextureAtlasAPI targetAtlas, BlockPos atBlockPos)
            => GenMesh(slot.Itemstack, targetAtlas, atBlockPos);

        public virtual MeshData GenMesh(ItemStack itemstack, ITextureAtlasAPI targetAtlas, BlockPos forBlockPos = null)
        {
            ICoreClientAPI coreClientAPI = api as ICoreClientAPI;
            curAtlas = targetAtlas;
            if (targetAtlas == coreClientAPI.ItemTextureAtlas)
            {
                return genMesh(coreClientAPI, itemstack, this);
            }

            MeshData meshData = genMesh(coreClientAPI, itemstack, this);
            meshData?.RenderPassesAndExtraBits?.Fill(MeshDefaultRenderPass);
            return meshData;
        }

        protected virtual short MeshDefaultRenderPass => 1;

        /// <summary>
        /// Mesh of the stack's own shape alone, not stepparented onto the wearer, for showing the
        /// piece off the body (a jewelry box, a display). The elements keep the coordinates they
        /// have in the shape file, so a caller places it by the mesh's bounds, not by its origin.
        /// </summary>
        public virtual MeshData GenStandaloneMesh(ItemStack itemstack, ITextureAtlasAPI targetAtlas)
        {
            if (api is not ICoreClientAPI capi) return null;

            CompositeShape compositeShape = GetStackShape(itemstack);
            if (compositeShape == null) return null;

            Shape shape = Vintagestory.API.Common.Shape.TryGet(capi, compositeShape.Base.CopyWithPathPrefixAndAppendixOnce("shapes/", ".json"));
            if (shape == null) return null;

            curAtlas = targetAtlas;
            PrepareTextures(itemstack);
            PrepareShape(shape, itemstack);

            nowTesselatingShape = shape;
            capi.Tesselator.TesselateShape(Code.FirstCodePart(), shape, out MeshData mesh, this);
            nowTesselatingShape = null;

            if (targetAtlas != capi.ItemTextureAtlas) mesh.RenderPassesAndExtraBits.Fill(MeshDefaultRenderPass);
            return mesh;
        }

        public override void OnBeforeRender(ICoreClientAPI capi, ItemStack itemstack, EnumItemRenderTarget target, ref ItemRenderInfo renderinfo)
        {
            if (target == EnumItemRenderTarget.HandTp)
            {
                bool sneak = capi.World.Player.Entity.Controls.Sneak;
                this.curOffY += ((sneak ? 0.4f : this.offY) - this.curOffY) * renderinfo.dt * 8f;
                renderinfo.Transform.Translation.X = this.curOffY;
                renderinfo.Transform.Translation.Y = this.curOffY * 1.2f;
                renderinfo.Transform.Translation.Z = this.curOffY * 1.2f;
            }
            string key = GetMeshCacheKey(itemstack) + utils.CANTarnish.CacheSuffix(canjewelry.config?.Tarnish, itemstack)
                + GemsCacheSuffix(itemstack);
            MeshRefLru cache = this.meshrefs;
            if (!cache.TryGet(key, out MultiTextureMeshRef modelref))
            {
                MeshData mesh = this.GenMesh(itemstack, capi.ItemTextureAtlas);
                // No shape: keep the item's default mesh rather than uploading nothing.
                if (mesh == null)
                {
                    base.OnBeforeRender(capi, itemstack, target, ref renderinfo);
                    return;
                }
                modelref = capi.Render.UploadMultiTextureMesh(mesh);
                cache.Put(key, modelref);
            }
            renderinfo.ModelRef = modelref;
            base.OnBeforeRender(capi, itemstack, target, ref renderinfo);
        }

        /// <summary>The gem type in every socket, so a stack changes mesh when a stone goes in or out.</summary>
        protected static string GemsCacheSuffix(ItemStack stack)
        {
            ITreeAttribute sockets = stack.Attributes.GetTreeAttribute(CANJWConstants.ITEM_ENCRUSTED_STRING);
            if (sockets == null) return "";
            var sb = new StringBuilder("-gems");
            foreach (var entry in sockets)
            {
                if (entry.Value is ITreeAttribute slot) sb.Append('-').Append(entry.Key).Append(':').Append(slot.GetString("gemtype"));
            }
            return sb.ToString();
        }

        public virtual Shape GetShape(ItemStack stack, Entity forEntity, string texturePrefixCode)
        {
            CompositeShape compGearShape = GetStackShape(stack);

            AssetLocation shapePath = compGearShape.Base.CopyWithPath("shapes/" + compGearShape.Base.Path + ".json");
            Shape gearShape = Vintagestory.API.Common.Shape.TryGet(api, shapePath);
            if (gearShape == null)
            {
                api.World.Logger.Warning("Entity armor shape {0} defined in {1} {2} not found or errored, was supposed to be at {3}. Armor piece will be invisible.",
                    compGearShape.Base, stack.Class, stack.Collectible.Code, shapePath);
                return null;
            }
            PrepareShape(gearShape, stack);
            return gearShape;
        }

        /// <summary>
        /// Last changes to a freshly loaded shape of this stack, before it is drawn in hand or worn.
        /// Whatever it depends on has to be in GetMeshCacheKey too.
        /// </summary>
        protected virtual void PrepareShape(Shape shape, ItemStack stack) { }

        public virtual void CollectTextures(ItemStack stack, Shape shape, string texturePrefixCode, Dictionary<string, CompositeTexture> intoDict)
        {
            if (this.api.Side is EnumAppSide.Server) return;

            // Local dict on purpose: the item is a singleton shared by every stack, and nothing
            // reads the tmpTextures field after this call - it is only a texSource backing store
            // for genMesh. Filling it here would just leave one stack's textures lying around.
            var textures = new Dictionary<string, AssetLocation>();
            FillTextureDict(textures, stack);
            utils.TarnishTint tarnish = utils.CANTarnish.Overlay(canjewelry.config?.Tarnish, stack);

            foreach (var texture in textures)
            {
                if (tarnish != null && utils.CANTarnish.IsMetalTexture(texture.Value))
                {
                    CompositeTexture tinted = utils.CANTarnish.Tinted(capi, texture.Value, tarnish);
                    capi.EntityTextureAtlas.GetOrInsertTexture(tinted, out int tintedSubId, out _);
                    tinted.Baked.TextureSubId = tintedSubId;
                    intoDict[texture.Key] = tinted;
                    continue;
                }

                CompositeTexture ctex = new CompositeTexture { Base = texture.Value };
                AssetLocation armorTexLoc = texture.Value;
                int textureSubId;

                (this.api as ICoreClientAPI).EntityTextureAtlas.GetOrInsertTexture(armorTexLoc, out textureSubId, out _, () =>
                {
                    IAsset texAsset = this.capi.Assets.TryGet(armorTexLoc.Clone().WithPathPrefixOnce("textures/").WithPathAppendixOnce(".png"));
                    return texAsset?.ToBitmap(capi);
                });

                ctex.Baked = new BakedCompositeTexture { BakedName = armorTexLoc, TextureSubId = textureSubId };
                intoDict[texture.Key] = ctex;
            }
        }

        public abstract string GetCategoryCode(ItemStack stack);

        public virtual CompositeShape GetAttachedShape(ItemStack stack, string slotCode) => GetStackShape(stack);
        public virtual string[] GetDisableElements(ItemStack stack) => null;
        public virtual string[] GetKeepElements(ItemStack stack) => null;
        // The tarnish step is part of both: a darker piece is another mesh with other textures.
        public virtual string GetTexturePrefixCode(ItemStack stack)
            => GetMeshCacheKey(stack) + utils.CANTarnish.CacheSuffix(canjewelry.config?.Tarnish, stack);
        public virtual bool IsAttachable(Entity toEntity, ItemStack itemStack) => true;

        public virtual string GetMeshCacheKey(ItemSlot slot)
            => GetMeshCacheKey(slot.Itemstack) + utils.CANTarnish.CacheSuffix(canjewelry.config?.Tarnish, slot.Itemstack);
        public abstract string GetMeshCacheKey(ItemStack itemstack);

        // Polishing works like the vanilla sewing kit: a cloth (canPolishStrength) on the mouse
        // cursor, clicked onto a tarnished piece, takes that much tarnish off and is used up.
        private static float PolishStrength(ItemStack stack)
            => stack?.ItemAttributes?["canPolishStrength"].AsFloat(0f) ?? 0f;

        public override int GetMergableQuantity(ItemStack sinkStack, ItemStack sourceStack, EnumMergePriority priority)
        {
            if (priority == EnumMergePriority.DirectMerge && PolishStrength(sourceStack) > 0f)
            {
                return utils.CANTarnish.Get(sinkStack) > 0f ? 1 : 0;
            }
            return base.GetMergableQuantity(sinkStack, sourceStack, priority);
        }

        public override void TryMergeStacks(ItemStackMergeOperation op)
        {
            float strength = PolishStrength(op.SourceSlot.Itemstack);
            if (op.CurrentPriority == EnumMergePriority.DirectMerge && strength > 0f)
            {
                ItemStack piece = op.SinkSlot.Itemstack;
                float tarnish = utils.CANTarnish.Get(piece);
                if (tarnish > 0f)
                {
                    utils.CANTarnish.Set(piece, tarnish - strength);
                    op.MovedQuantity = 1;
                    op.SourceSlot.TakeOut(1);
                    op.SourceSlot.MarkDirty();
                    op.SinkSlot.MarkDirty();
                }
                return;
            }
            base.TryMergeStacks(op);
        }

        /// <summary>
        /// The mod's name for a slot it adds, else the game's for a vanilla one (head, face,
        /// neck...), else the code itself.
        /// </summary>
        private static string ClothCategoryName(string category)
        {
            string own = "canjewelry:clothcategory-" + category;
            if (Lang.HasTranslation(own)) return Lang.Get(own);
            string game = "game:clothcategory-" + category.ToLowerInvariant();
            return Lang.HasTranslation(game) ? Lang.Get(game) : category;
        }

        public override void GetHeldItemInfo(ItemSlot inSlot, StringBuilder dsc, IWorldAccessor world, bool withDebugInfo)
        {
            base.GetHeldItemInfo(inSlot, dsc, world, withDebugInfo);

            if (canjewelry.config?.Tarnish?.Enabled == true && utils.CANTarnish.DaysToFull(canjewelry.config.Tarnish, inSlot.Itemstack) > 0f)
            {
                float tarnish = utils.CANTarnish.Get(inSlot.Itemstack);
                dsc.AppendLine(Lang.Get("canjewelry:item-shine", (int)Math.Round((1f - tarnish) * 100)));
                if (tarnish > 0f)
                {
                    dsc.AppendLine(Lang.Get("canjewelry:item-tarnish-buff-loss",
                        (int)Math.Round((1f - utils.CANTarnish.BuffMult(canjewelry.config.Tarnish, inSlot.Itemstack)) * 100)));
                }
            }

            if ((api as ICoreClientAPI).Settings.Bool["extendedDebugInfo"])
            {
                // The mod's own slots (forehead, nose, waist...) are not in the vanilla enum, so
                // DressType is Unknown for them although the item names a category.
                string category = inSlot.Itemstack.Attributes.GetString("clothescategory", null)
                    ?? inSlot.Itemstack.ItemAttributes?["clothescategory"].AsString(null);
                dsc.AppendLine(category == null
                    ? Lang.Get("Cloth Category: Unknown")
                    : Lang.Get("Cloth Category: {0}", ClothCategoryName(category)));
            }
        }
    }
}

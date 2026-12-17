using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using canjewelry.src.be;
using canjewelry.src.jewelry;
using canjewelry.src.render;
using canjewelry.src.utils;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace canjewelry.src.items
{
    public class CANItemGemCuttingWorkItem : Item
    {
        private const string WorkItemMeshPrefix = "canjewelry:workItemMesh-";
        private const string ClearWorkItemMeshPrefix = "canjewelry:clearWorkItem-";

        public override void OnLoaded(ICoreAPI api)
        {
            base.OnLoaded(api);
        }

        /// <summary>Disposes and forgets the mesh cached for this work item stack, if any.</summary>
        internal static void DropCachedMesh(ICoreAPI api, ItemStack workitemStack)
        {
            int meshrefId = workitemStack?.Attributes?.GetInt(CANJWConstants.MESH_REF_ID, -1) ?? -1;
            if (meshrefId == -1) return;

            string key = WorkItemMeshPrefix + meshrefId;
            if (api.ObjectCache.TryGetValue(key, out object cached)) (cached as MultiTextureMeshRef)?.Dispose();
            ObjectCacheUtil.Delete(api, key);
        }

        public override void OnUnloaded(ICoreAPI api)
        {
            if (api.Side == EnumAppSide.Client)
            {
                MeshRefLru.DisposeCachedByPrefix(api, WorkItemMeshPrefix);
                MeshRefLru.DisposeCachedByPrefix(api, ClearWorkItemMeshPrefix);
            }
            base.OnUnloaded(api);
        }
        public override void OnBeforeRender(ICoreClientAPI capi, ItemStack itemstack, EnumItemRenderTarget target, ref ItemRenderInfo renderinfo)
        {
            if (!itemstack.Attributes.HasAttribute("voxels"))
            {
                // This item has no "metal" variant, so the key used to be the same string for every
                // one of them - and a bare "clearWorkItem" at that, in a cache the whole game shares.
                // The mesh is textured by what is being worked, so that goes into the key too: without
                // it the first carving or gem drawn was handed to every work item after it.
                string material = CANCarving.IsCarving(itemstack)
                    ? CANCarving.TextureOf(itemstack)
                    : itemstack.Attributes.GetString(CANJWConstants.GEM_TYPE_IN_SOCKET, CANJWConstants.FALLBACK_GEM_TYPE);
                MultiTextureMeshRef ccmr = ObjectCacheUtil.GetOrCreate<MultiTextureMeshRef>(capi, ClearWorkItemMeshPrefix + this.Code?.Path + "-" + material, delegate
                {
                    byte[,,] voxels = new byte[16, 14, 16];
                    ItemIngot.CreateVoxelsFromIngot(capi, ref voxels, false);
                    MeshData mesh = CANItemGemCuttingWorkItem.GenMesh(capi, itemstack, voxels);
                    return capi.Render.UploadMultiTextureMesh(mesh);
                });
                renderinfo.ModelRef = ccmr;
                base.OnBeforeRender(capi, itemstack, target, ref renderinfo);
                return;
            }
            int meshrefId = itemstack.Attributes.GetInt(CANJWConstants.MESH_REF_ID, -1);
            if (meshrefId == -1)
            {
                meshrefId = ++CANItemGemCuttingWorkItem.nextMeshRefId;
            }
            // Keyed by a bare number before, in the cache every mod shares - two mods counting their
            // own meshes from one would have handed each other's meshes out.
            renderinfo.ModelRef = ObjectCacheUtil.GetOrCreate<MultiTextureMeshRef>(capi, WorkItemMeshPrefix + meshrefId, delegate
            {
                byte[,,] voxels = CANItemGemCuttingWorkItem.GetVoxels(itemstack);
                MeshData mesh = CANItemGemCuttingWorkItem.GenMesh(capi, itemstack, voxels);
                return capi.Render.UploadMultiTextureMesh(mesh);
            });
            itemstack.Attributes.SetInt(CANJWConstants.MESH_REF_ID, meshrefId);
            base.OnBeforeRender(capi, itemstack, target, ref renderinfo);
        }
        public static MeshData GenMesh(ICoreClientAPI capi, ItemStack workitemStack, byte[,,] voxels)
        {
            if (workitemStack == null)
            {
                return null;
            }
            MeshData workItemMesh = new MeshData(24, 36, false, true, true, true);
            workItemMesh.CustomBytes = new CustomMeshDataPartByte
            {
                Conversion = DataConversion.NormalizedFloat,
                Count = workItemMesh.VerticesCount,
                InterleaveSizes = new int[]
                {
                    1
                },
                Instanced = false,
                InterleaveOffsets = new int[1],
                InterleaveStride = 1,
                Values = new byte[workItemMesh.VerticesCount]
            };
            TextureAtlasPosition tposSlag;
            TextureAtlasPosition tposMetal;

            string gemBase = workitemStack.Attributes.GetString(CANJWConstants.GEM_TYPE_IN_SOCKET, CANJWConstants.FALLBACK_GEM_TYPE);
            if (!canjewelry.gems_textures.TryGetValue(gemBase, out string assetPath))
            {
                canjewelry.gems_textures.TryGetValue(CANJWConstants.FALLBACK_GEM_TYPE, out assetPath);
            }
            //AssetLocation asset = canjewelry.capi.Assets.TryGet(assetPath + ".png")?.Location;

            string gemAssetLocationStr;
            if (CANCarving.IsCarving(workitemStack))
            {
                gemAssetLocationStr = new AssetLocation(CANCarving.TextureOf(workitemStack)).WithPathAppendixOnce(".png").ToString();
            }
            else if(!canjewelry.gems_textures_pngs.TryGetValue(gemBase, out gemAssetLocationStr))
            {
                gemAssetLocationStr = "canjewelry:item/gem/diamond.png";
            }
            capi.ItemTextureAtlas.GetOrInsertTexture(new AssetLocation(gemAssetLocationStr), out var id, out tposMetal);

            tposSlag = capi.BlockTextureAtlas.GetPosition(capi.World.GetBlock(new AssetLocation("game:anvil-copper")), "ironbloom", false); 

            MeshData metalVoxelMesh = CubeMeshUtil.GetCubeOnlyScaleXyz(0.03125f, 0.03125f, new Vec3f(0.03125f, 0.03125f, 0.03125f));
            CubeMeshUtil.SetXyzFacesAndPacketNormals(metalVoxelMesh);
            metalVoxelMesh.CustomBytes = new CustomMeshDataPartByte
            {
                Conversion = DataConversion.NormalizedFloat,
                Count = metalVoxelMesh.VerticesCount,
                Values = new byte[metalVoxelMesh.VerticesCount]
            };
            for (int i = 0; i < 6; i++)
            {
                metalVoxelMesh.AddTextureId(tposMetal.atlasTextureId);
            }
            metalVoxelMesh.XyzFaces = (byte[])CubeMeshUtil.CubeFaceIndices.Clone();
            metalVoxelMesh.XyzFacesCount = 6;
            metalVoxelMesh.Rgba.Fill((byte)255);
            MeshData slagVoxelMesh = metalVoxelMesh.Clone();
            for (int j = 0; j < metalVoxelMesh.Uv.Length; j++)
            {
                if (j % 2 > 0)
                {
                    metalVoxelMesh.Uv[j] = tposMetal.y1 + metalVoxelMesh.Uv[j] * 2f / (float)capi.BlockTextureAtlas.Size.Height;
                    slagVoxelMesh.Uv[j] = tposSlag.y1 + slagVoxelMesh.Uv[j] * 2f / (float)capi.BlockTextureAtlas.Size.Height;
                }
                else
                {
                    metalVoxelMesh.Uv[j] = tposMetal.x1 + metalVoxelMesh.Uv[j] * 2f / (float)capi.BlockTextureAtlas.Size.Width;
                    slagVoxelMesh.Uv[j] = tposSlag.x1 + slagVoxelMesh.Uv[j] * 2f / (float)capi.BlockTextureAtlas.Size.Width;
                }
            }
            MeshData metVoxOffset = metalVoxelMesh.Clone();
            MeshData slagVoxOffset = slagVoxelMesh.Clone();
            // CreateVoxelsFromIngot swaps in a [16,6,16] array, so bounds come from the array itself
            int sizeX = Math.Min(16, voxels.GetLength(0));
            int sizeY = Math.Min(7, voxels.GetLength(1));
            int sizeZ = Math.Min(16, voxels.GetLength(2));
            for (int x = 0; x < sizeX; x++)
            {
                for (int y = 0; y < sizeY; y++)
                {
                    for (int z = 0; z < sizeZ; z++)
                    {
                        EnumVoxelMaterial mat = (EnumVoxelMaterial)voxels[x, y, z];
                        if (mat != EnumVoxelMaterial.Empty)
                        {
                            float px = (float)x / 16f;
                            float py = 0.625f + (float)y / 16f;
                            float pz = (float)z / 16f;
                            MeshData mesh = (mat == EnumVoxelMaterial.Metal) ? metalVoxelMesh : slagVoxelMesh;
                            MeshData meshVoxOffset = (mat == EnumVoxelMaterial.Metal) ? metVoxOffset : slagVoxOffset;
                            for (int k = 0; k < mesh.xyz.Length; k += 3)
                            {
                                meshVoxOffset.xyz[k] = px + mesh.xyz[k];
                                meshVoxOffset.xyz[k + 1] = py + mesh.xyz[k + 1];
                                meshVoxOffset.xyz[k + 2] = pz + mesh.xyz[k + 2];
                            }
                            float textureSize = 32f / (float)capi.BlockTextureAtlas.Size.Width;
                            float offsetX = px * textureSize;
                            float offsetY = py * 32f / (float)capi.BlockTextureAtlas.Size.Width;
                            float offsetZ = pz * textureSize;
                            for (int l = 0; l < mesh.Uv.Length; l += 2)
                            {
                                meshVoxOffset.Uv[l] = mesh.Uv[l] + GameMath.Mod(offsetX + offsetY, textureSize);
                                meshVoxOffset.Uv[l + 1] = mesh.Uv[l + 1] + GameMath.Mod(offsetZ + offsetY, textureSize);
                            }
                            for (int m = 0; m < meshVoxOffset.CustomBytes.Values.Length; m++)
                            {
                                byte glowSub = (byte)GameMath.Clamp(10 * (Math.Abs(x - 8) + Math.Abs(z - 8) + Math.Abs(y - 2)), 100, 250);
                                meshVoxOffset.CustomBytes.Values[m] = ((byte)((mat == EnumVoxelMaterial.Metal) ? 0 : glowSub));
                            }
                            workItemMesh.AddMeshData(meshVoxOffset);
                        }
                    }
                }
            }
            workItemMesh.Translate(0, -0.5f, 0);
            return workItemMesh;
        }
        public static byte[,,] GetVoxels(ItemStack workitemStack)
        {
            return BlockEntityGemCuttingTable.deserializeVoxels(workitemStack.Attributes.GetBytes("voxels", null));
        }
        public override void GetHeldItemInfo(ItemSlot inSlot, StringBuilder dsc, IWorldAccessor world, bool withDebugInfo)
        {
            base.GetHeldItemInfo(inSlot, dsc, world, withDebugInfo);
            int recipeId = inSlot.Itemstack.Attributes.GetInt("selectedRecipeId", 0);
            GemCuttingRecipe recipe = canjewelry.gemCuttingRecipes.FirstOrDefault((GemCuttingRecipe r) => r.RecipeId == recipeId);
            if (recipe == null)
            {
                dsc.AppendLine("Unknown work item");
                return;
            }
            dsc.AppendLine(Lang.Get("Unfinished {0}", new object[]
            {
                recipe.Output.ResolvedItemstack.GetName()
            }));
            var attrs = inSlot.Itemstack.Attributes;
            if (CANCarving.IsCarving(inSlot.Itemstack)) return;
            cb.CANGemAppraisalCB.AppendRoughInfo(dsc, attrs,
                attrs.GetString(CANJWConstants.ENCRUSTED_GEM_SIZE), attrs.GetString(CANJWConstants.GEM_TYPE_IN_SOCKET));
        }
        public List<GemCuttingRecipe> GetMatchingRecipes(ItemStack stack)
        {
            stack = this.GetBaseMaterial(stack);
            return cb.CANGemCuttableCB.FindMatchingRecipes(stack, checkRecipeAttributes: false);
        }
        /*public bool CanWork(ItemStack stack)
        {
            float temperature = stack.Collectible.GetTemperature(api.World, stack);
            float meltingpoint = stack.Collectible.GetMeltingPoint(api.World, null, new DummySlot(stack));

            if (stack.Collectible.Attributes?["workableTemperature"].Exists == true)
            {
                return stack.Collectible.Attributes["workableTemperature"].AsFloat(meltingpoint / 2) <= temperature;
            }

            return temperature >= meltingpoint / 2;
        }*/
        /*public ItemStack TryPlaceOn(ItemStack stack, BlockEntityGemCuttingTable beAnvil)
        {
            if (beAnvil.WorkItemStack != null)
            {
                return null;
            }
            try
            {
                beAnvil.Voxels = BlockEntityGemCuttingTable.deserializeVoxels(stack.Attributes.GetBytes("voxels", null));
                beAnvil.SelectedRecipeId = stack.Attributes.GetInt("selectedRecipeId", 0);
            }
            catch (Exception)
            {
            }
            return stack.Clone();
        }*/
        public ItemStack GetBaseMaterial(ItemStack stack)
            => CANCarving.IsCarving(stack) ? CANCarving.MaterialOf(api.World, stack) : cb.CANGemCuttableCB.RoughGemOfWorkItem(api.World, stack);
        public int GetRequiredGemCuttingTableTier(ItemStack stack)
        {
            return 0;
        }

        private static int nextMeshRefId;
        public bool isBlisterSteel;
    }
}

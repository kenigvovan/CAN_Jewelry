using canjewelry.src.utils;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace canjewelry.src.render
{
    /// <summary>
    /// Meshes of rough gems with their own shape, built the first time one is drawn and dropped
    /// when it has gone longest unseen. A world can hold any number of such gems; only the ones
    /// on screen lately take memory.
    /// </summary>
    public static class CANGemShapeMeshCache
    {
        private const int Capacity = 256;

        private static readonly MeshRefLru meshes = new MeshRefLru(Capacity);

        /// <summary>The mesh of a gem with its own shape; null when it has none or the shape cannot be built.</summary>
        public static MultiTextureMeshRef Get(ICoreClientAPI capi, ItemStack stack)
        {
            if (!(stack?.Item is Item item) || !CANGemRoughShape.HasSeed(stack)) return null;
            string key = item.Code + "|" + CANGemRoughShape.SeedOf(stack);

            if (meshes.TryGet(key, out MultiTextureMeshRef cached)) return cached;

            Shape shape = CANGemRoughShape.ShapeFor(capi, stack);
            if (shape == null) return null;
            shape.ResolveReferences(capi.Logger, "canjewelry rough gem " + key);
            var texSource = new CANTexSource(capi, capi.ItemTextureAtlas, item.Textures, "rough gem " + item.Code);
            capi.Tesselator.TesselateShape("canjewelry rough gem", shape, out MeshData mesh, texSource);
            if (mesh == null) return null;

            MultiTextureMeshRef meshRef = capi.Render.UploadMultiTextureMesh(mesh);
            meshes.Put(key, meshRef);
            return meshRef;
        }

        public static void Clear() => meshes.DisposeAll();
    }
}

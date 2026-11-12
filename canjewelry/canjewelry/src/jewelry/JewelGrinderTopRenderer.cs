using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Vintagestory.API.Client;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent.Mechanics;

namespace canjewelry.src.jewelry
{
    public class JewelGrinderTopRenderer : IRenderer, IDisposable
    {
        internal bool ShouldRender;

        internal bool ShouldRotateAutomated;

        public BEBehaviorMPConsumer mechPowerPart;

        private ICoreClientAPI api;

        private BlockPos pos;

        public MeshRef meshref;

        public MeshRef shaftMeshref;

        // Sides with a connected axle; set by the block entity.
        public BlockFacing[] ShaftFaces = Array.Empty<BlockFacing>();

        public Matrixf ModelMat = new Matrixf();

        public float AngleRad;
        // The disc turns this many times per turn of the input shaft, as through a step-up gear:
        // at the shaft's own pace it looked idle. Whole numbers only - the network angle wraps at
        // a full turn, and a fraction would make the disc jump there.
        private const float DiscSpeedMult = 3f;

        public double RenderOrder => 0.5;

        public int RenderRange => 24;

        public JewelGrinderTopRenderer(ICoreClientAPI coreClientAPI, BlockPos pos, MeshData mesh)
        {
            api = coreClientAPI;
            this.pos = pos;
            meshref = coreClientAPI.Render.UploadMesh(mesh);
        }
        public void OnRenderFrame(float deltaTime, EnumRenderStage stage)
        {
            if (meshref != null && !meshref.Disposed && ShouldRender)
            {
                IRenderAPI render = api.Render;
                Vec3d cameraPos = api.World.Player.Entity.CameraPos;
                render.GlDisableCullFace();
                render.GlToggleBlend(blend: true);
                IStandardShaderProgram standardShaderProgram = render.PreparedStandardShader(pos.X, pos.Y, pos.Z);
                standardShaderProgram.Tex2D = api.BlockTextureAtlas.AtlasTextures[0].TextureId;
                standardShaderProgram.ModelMatrix = ModelMat.Identity().Translate((double)pos.X - cameraPos.X, (double)pos.Y - cameraPos.Y, (double)pos.Z - cameraPos.Z).Translate(0.5f, 0f, 0.5f)
                    .RotateY(AngleRad * DiscSpeedMult)
                    .Translate(-0.5f, -0f, -0.5f)
                    .Scale(1f,1f,1f)
                    .Values;
                standardShaderProgram.ViewMatrix = render.CameraMatrixOriginf;
                standardShaderProgram.ProjectionMatrix = render.CurrentProjectionMatrix;
                render.RenderMesh(meshref);

                // Input shaft per connected side: modelled along +X, turned to the side, spun about its own axis.
                if (shaftMeshref != null && !shaftMeshref.Disposed)
                {
                    foreach (BlockFacing face in ShaftFaces)
                    {
                        standardShaderProgram.ModelMatrix = ModelMat.Identity().Translate((double)pos.X - cameraPos.X, (double)pos.Y - cameraPos.Y, (double)pos.Z - cameraPos.Z).Translate(0.5f, 0.5f, 0.5f)
                            .RotateY(face.HorizontalAngleIndex * GameMath.PIHALF)
                            .RotateX(AngleRad)
                            .Translate(-0.5f, -0.5f, -0.5f)
                            .Values;
                        render.RenderMesh(shaftMeshref);
                    }
                }
                standardShaderProgram.Stop();
               /* if (ShouldRotateManual)
                {
                    AngleRad += deltaTime * 40f * ((float)Math.PI / 180f);
                }*/

                if (ShouldRotateAutomated)
                {
                    // Spindle and disc are one rigid part on the input shaft, so they turn with the gear below (as vanilla quern).
                    AngleRad = mechPowerPart.AngleRad;
                }
            }
        }

        public void Dispose()
        {
            // Registered on the Opaque stage only (BEJewelGrinder.Initialize).
            api.Event.UnregisterRenderer(this, EnumRenderStage.Opaque);
            meshref?.Dispose();
            meshref = null;
            shaftMeshref?.Dispose();
            shaftMeshref = null;
        }
    }
}

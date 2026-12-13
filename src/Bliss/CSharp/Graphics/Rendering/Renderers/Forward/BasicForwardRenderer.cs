using System.Numerics;
using Bliss.CSharp.Camera.Dim3;
using Bliss.CSharp.Graphics.Pipelines;
using Bliss.CSharp.Graphics.Pipelines.Buffers;
using Bliss.CSharp.Graphics.Pipelines.Textures;
using Bliss.CSharp.Graphics.Rendering.Renderers.Sky;
using Bliss.CSharp.Graphics.Rendering.Renderers.Sky.Environment;
using Bliss.CSharp.Materials;
using Veldrith;

namespace Bliss.CSharp.Graphics.Rendering.Renderers.Forward;

public class BasicForwardRenderer : Disposable, IRenderer {
    
    /// <summary>
    /// The graphics device used for rendering.
    /// </summary>
    public GraphicsDevice GraphicsDevice { get; private set; }
    
    /// <summary>
    /// Gets or sets the skybox used for rendering the background environment in a 3D scene.
    /// </summary>
    public ISkybox? SkyBox { get; set; }
    
    /// <summary>
    /// Gets or sets the provider of the environment data that the renderer lights the scene with, for example the maps for ambient and reflected light.
    /// If <see langword="null"/>, the scene gets no environment lighting.
    /// </summary>
    public IEnvironmentProvider? EnvironmentProvider { get; set; }
    
    /// <summary>
    /// Occurs after the skybox/background was rendered and before opaque geometry is rendered.
    /// </summary>
    public event Action<CommandList, Framebuffer>? BeforeOpaquePass;
    
    /// <summary>
    /// Occurs after opaque geometry was rendered and before translucent geometry is rendered.
    /// </summary>
    public event Action<CommandList, Framebuffer>? AfterOpaquePass;
    
    /// <summary>
    /// Occurs after translucent geometry was rendered and before renderer-internal fullscreen passes.
    /// </summary>
    public event Action<CommandList, Framebuffer>? AfterTranslucentPass;
    
    /// <summary>
    /// List of opaque renderables waiting to be drawn.
    /// </summary>
    private List<Renderable> _opaqueRenderables;
    
    /// <summary>
    /// List of translucent renderables waiting to be drawn.
    /// </summary>
    private List<Renderable> _translucentRenderables;
    
    /// <summary>
    /// Description of the pipeline used for rendering.
    /// </summary>
    private SimplePipelineDescription _pipelineDescription;
    
    /// <summary>
    /// Represents a basic forward renderer that handles rendering operations using a forward rendering pipeline.
    /// </summary>
    /// <param name="graphicsDevice">The graphics device responsible for rendering operations and resource management.</param>
    /// <param name="skyBox">An optional skybox instance used to render the background of the scene.</param>
    /// <param name="environmentProvider">An optional provider of the environment data that the scene is lit with. If <see langword="null"/>, the scene gets no environment lighting.</param>
    public BasicForwardRenderer(GraphicsDevice graphicsDevice, ISkybox? skyBox = null, IEnvironmentProvider? environmentProvider = null) {
        this.GraphicsDevice = graphicsDevice;
        this.SkyBox = skyBox;
        this.EnvironmentProvider = environmentProvider;
        
        // Create lists for renderables.
        this._opaqueRenderables = new List<Renderable>();
        this._translucentRenderables = new List<Renderable>();
        
        // Create the main pipeline description.
        this._pipelineDescription = new SimplePipelineDescription() {
            DepthStencilState = DepthStencilStateDescription.DEPTH_ONLY_LESS_EQUAL,
            PrimitiveTopology = PrimitiveTopology.TriangleList
        };
    }
    
    /// <summary>
    /// Queues a renderable for drawing.
    /// </summary>
    /// <param name="renderable">The renderable to draw.</param>
    public void DrawRenderable(Renderable renderable) {
        if (renderable.Material.RenderMode == RenderMode.Translucent) {
            this._translucentRenderables.Add(renderable);
        }
        else {
            this._opaqueRenderables.Add(renderable);
        }
    }
    
    /// <summary>
    /// Executes the rendering process for drawing opaque and translucent renderable objects.
    /// </summary>
    /// <param name="commandList">The command list used to execute rendering commands.</param>
    /// <param name="framebuffer">The framebuffer defining the rendering target and its properties.</param>
    public void Draw(CommandList commandList, Framebuffer framebuffer) {
        Cam3D? cam3D = Cam3D.ActiveCamera;
        
        if (cam3D == null) {
            this._opaqueRenderables.Clear();
            this._translucentRenderables.Clear();
            return;
        }
        
        // Cull renderables.
        this.CullRenderables(this._opaqueRenderables, cam3D.GetFrustum());
        this.CullRenderables(this._translucentRenderables, cam3D.GetFrustum());
        
        // Draw Skybox.
        this.SkyBox?.Draw(commandList, framebuffer, cam3D.GetProjection(), cam3D.GetView());
        
        // Order renderables.
        this._opaqueRenderables.Sort((a, b) => Vector3.DistanceSquared(a.GetTransforms()[0].Translation, cam3D.Position).CompareTo(Vector3.DistanceSquared(b.GetTransforms()[0].Translation, cam3D.Position)));
        this._translucentRenderables.Sort((a, b) => Vector3.DistanceSquared(b.GetTransforms()[0].Translation, cam3D.Position).CompareTo(Vector3.DistanceSquared(a.GetTransforms()[0].Translation, cam3D.Position)));
        
        // Set the pipeline output.
        this._pipelineDescription.Outputs = framebuffer.OutputDescription;
        
        // Update opaques renderable buffers.
        foreach (Renderable renderable in this._opaqueRenderables) {
            this.UpdateRenderableBuffer(commandList, renderable);
        }
        
        // Update translucent renderable buffers.
        foreach (Renderable renderable in this._translucentRenderables) {
            this.UpdateRenderableBuffer(commandList, renderable);
        }
        
        this.BeforeOpaquePass?.Invoke(commandList, framebuffer);
        
        // Draw opaques renderables.
        foreach (Renderable renderable in this._opaqueRenderables) {
            this.DrawPreparedRenderable(commandList, cam3D, renderable);
        }
        
        this.AfterOpaquePass?.Invoke(commandList, framebuffer);
        
        // Draw translucent renderables.
        foreach (Renderable renderable in this._translucentRenderables) {
            this.DrawPreparedRenderable(commandList, cam3D, renderable);
        }
        
        this.AfterTranslucentPass?.Invoke(commandList, framebuffer);
        
        // Clean up.
        this._opaqueRenderables.Clear();
        this._translucentRenderables.Clear();
    }
    
    /// <summary>
    /// Draws a prepared renderable object by configuring necessary buffers, setting up pipeline parameters, and executing the rendering process.
    /// </summary>
    /// <param name="commandList">The command list used for issuing rendering commands.</param>
    /// <param name="camera">The 3D camera providing view and projection matrices for rendering.</param>
    /// <param name="renderable">The renderable object containing mesh, material, transforms, and other rendering data to be processed.</param>
    private void DrawPreparedRenderable(CommandList commandList, Cam3D camera, Renderable renderable) {
        
        // Set the main pipeline parameters.
        this._pipelineDescription.BlendState = renderable.Material.BlendState;
        this._pipelineDescription.RasterizerState = renderable.Material.RasterizerState;
        this._pipelineDescription.BufferLayouts = renderable.Material.Effect.GetBufferLayouts();
        this._pipelineDescription.TextureLayouts = renderable.Material.Effect.GetTextureLayouts();
        this._pipelineDescription.ShaderSet = new ShaderSetDescription(renderable.Mesh.VertexFormat.Layouts, renderable.Material.Effect.Shaders);
        
        // Set pipeline.
        commandList.SetPipeline(renderable.Material.Effect.GetPipeline(this._pipelineDescription).Pipeline);
        
        // Set matrix buffer.
        commandList.SetGraphicsResourceSet(renderable.Material.Effect.GetBufferLayoutSlot("MatrixBuffer"), camera.GetMatrixBuffer().GetResourceSet(renderable.Material.Effect.GetBufferLayout("MatrixBuffer")));
        
        // Set transform buffer.
        commandList.SetGraphicsResourceSet(renderable.Material.Effect.GetBufferLayoutSlot("TransformBuffer"), renderable.GetTransformBuffer().GetResourceSet(renderable.Material.Effect.GetBufferLayout("TransformBuffer")));
        
        // Set bone buffer.
        if (renderable.HasBones) {
            SimpleUniformBuffer<Matrix4x4>? boneBuffer = renderable.GetBoneBuffer();
            
            if (boneBuffer != null) {
                commandList.SetGraphicsResourceSet(renderable.Material.Effect.GetBufferLayoutSlot("BoneBuffer"), boneBuffer.GetResourceSet(renderable.Material.Effect.GetBufferLayout("BoneBuffer")));
            }
        }
        
        // Set material map buffer.
        commandList.SetGraphicsResourceSet(renderable.Material.Effect.GetBufferLayoutSlot("MaterialBuffer"), renderable.GetMaterialBuffer().GetResourceSet(renderable.Material.Effect.GetBufferLayout("MaterialBuffer")));
        
        // Set material texture.
        foreach (SimpleTextureLayout textureLayout in renderable.Material.Effect.GetTextureLayouts()) {
            foreach (MaterialMapKey mapKey in renderable.Material.GetMaterialMapKeys()) {
                if (textureLayout.Name == mapKey.Name) {
                    string mapName = textureLayout.Name;
                    MaterialMap map = renderable.Material.GetMaterialMap(mapKey)!;
                    ResourceSet? resourceSet = map.GetTextureResourceSet(map.Sampler ?? GraphicsHelper.GetSampler(this.GraphicsDevice, SamplerType.PointWrap), renderable.Material.Effect.GetTextureLayout(mapName));
                    
                    if (resourceSet != null) {
                        commandList.SetGraphicsResourceSet(renderable.Material.Effect.GetTextureLayoutSlot(mapName), resourceSet);
                    }
                }
            }
        }
        
        // Apply effect.
        renderable.Material.Effect.Apply(commandList, renderable.Material);
        
        // Draw renderable and set vertex/index buffers.
        if (renderable.Mesh.IndexCount > 0) {
            
            // Set vertex and index buffer.
            commandList.SetVertexBuffer(0, renderable.Mesh.VertexBuffer);
            commandList.SetIndexBuffer(renderable.Mesh.IndexBuffer, IndexFormat.UInt32);
            
            if (renderable.UseInstancing) {
                
                // Set the instance buffer.
                commandList.SetVertexBuffer(1, renderable.GetInstanceVertexBuffer());
                
                // Draw.
                commandList.DrawIndexed(renderable.Mesh.IndexCount, renderable.VisibleInstanceCount, 0, 0, 0);
            }
            else {
                
                // Draw.
                commandList.DrawIndexed(renderable.Mesh.IndexCount);
            }
        }
        else {
            
            // Set vertex buffer.
            commandList.SetVertexBuffer(0, renderable.Mesh.VertexBuffer);
            
            if (renderable.UseInstancing) {
                
                // Set the instance buffer.
                commandList.SetVertexBuffer(1, renderable.GetInstanceVertexBuffer());
                
                // Draw.
                commandList.Draw(renderable.Mesh.VertexCount, renderable.VisibleInstanceCount, 0, 0);
            }
            else {
                
                // Draw.
                commandList.Draw(renderable.Mesh.VertexCount);
            }
        }
    }
    
    /// <summary>
    /// Updates the necessary GPU buffers for the specified renderable based on its dirty state.
    /// </summary>
    /// <param name="commandList">The command list used to issue GPU commands.</param>
    /// <param name="renderable">The renderable object whose buffers need to be updated.</param>
    private void UpdateRenderableBuffer(CommandList commandList, Renderable renderable) {
        
        // Update transform buffer.
        if (renderable.IsTransformBufferDirty) {
            renderable.UpdateTransformBuffer(commandList);
        }
        
        // Update instance vertex buffer.
        if (renderable.IsInstanceVertexBufferDirty) {
            renderable.UpdateInstanceVertexBuffer(commandList);
        }
        
        // Update bone buffer.
        if (renderable.IsBoneBufferDirty) {
            renderable.UpdateBoneBuffer(commandList);
        }
        
        // Update material buffer.
        if (renderable.IsMaterialBufferDirty) {
            renderable.UpdateMaterialBuffer(commandList);
        }
    }
    
    /// <summary>
    /// Removes renderables that are not visible within the specified view frustum.
    /// </summary>
    /// <param name="renderables">The collection of renderables to test and remove from when they are outside the frustum or otherwise not visible.</param>
    /// <param name="frustum">The view frustum used to determine renderable visibility.</param>
    private void CullRenderables(List<Renderable> renderables, Frustum frustum) {
        renderables.RemoveAll(renderable => !renderable.PrepareVisibility(frustum));
    }
    
    protected override void Dispose(bool disposing) { }
}
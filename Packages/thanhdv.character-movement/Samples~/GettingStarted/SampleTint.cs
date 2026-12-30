using UnityEngine;
using UnityEngine.Rendering;

/// <summary>Gives the object the default material of the render pipeline in use, if there is one, and tints it.</summary>
[ExecuteAlways, RequireComponent(typeof(Renderer))]
public sealed class SampleTint : MonoBehaviour
{
    [SerializeField] private Color color = Color.white;

    private void OnEnable()
    {
        Renderer drawn = GetComponent<Renderer>();
        RenderPipelineAsset pipeline = GraphicsSettings.currentRenderPipeline;

        if (pipeline != null && pipeline.defaultMaterial != null)
        {
            drawn.sharedMaterial = pipeline.defaultMaterial;
        }

        MaterialPropertyBlock block = new();
        block.SetColor("_Color", color);
        block.SetColor("_BaseColor", color);
        drawn.SetPropertyBlock(block);
    }
}

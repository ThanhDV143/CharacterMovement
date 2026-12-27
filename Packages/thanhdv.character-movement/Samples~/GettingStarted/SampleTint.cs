using UnityEngine;
using UnityEngine.Rendering;

/// <summary>Colors the object with the default material of the project, so that the sample looks the same in every render pipeline.</summary>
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

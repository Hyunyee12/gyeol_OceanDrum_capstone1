using UnityEngine.Rendering.HighDefinition;

namespace ResonanceHorizon
{
[System.Serializable]
public sealed class OceanDrumWhitewaterPass : CustomPass
{
    public OceanDrumWhitewater whitewater;

    protected override void Execute(CustomPassContext context)
    {
        if (whitewater)
            whitewater.DrawCamera(context.cmd, context.hdCamera.camera);
    }
}
}

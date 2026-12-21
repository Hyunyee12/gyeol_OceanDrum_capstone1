using System;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.UI;
using Wave = ResonanceHorizon.OceanDrumHeightmapWave;

internal sealed class OceanDrumTwoWallOutput : MonoBehaviour
{
#if OCEANDRUM_SHARED_WAVE
    internal static readonly bool SharedWave = true;
#else
    internal static readonly bool SharedWave = false;
#endif
    private const string SwapKey = "OceanDrum.Projectors.Swap";
    private readonly RenderTexture[] textures = new RenderTexture[2];
    private readonly Canvas[] canvases = new Canvas[2];
    private readonly RawImage[] images = new RawImage[2];
    private readonly Material[] materials = new Material[2];
    private readonly GameObject[] backgrounds = new GameObject[2];
    private Camera left;
    private Camera right;
    private Wave wave;
    private OceanDrumProjectionMapper mapper;
    private ResonanceHorizon.OceanDrumWhitewater whitewater;
    private Camera[] previousWhitewaterCameras;
    private CustomPass motionPass;
    private bool swapped;

    internal RenderTexture GetTexture(int wall) => textures[SharedWave ? 0 : wall];

    internal void Initialize(Camera source, Wave surface, OceanDrumProjectionMapper projection, Shader shader)
    {
        left = source;
        wave = surface;
        mapper = projection;
        for (int i = 1; i <= 2; i++) Display.displays[i].Activate();

        if (!SharedWave)
        {
            var second = new GameObject("Right wall wave camera");
            second.SetActive(false);
            right = second.AddComponent<Camera>();
            right.CopyFrom(left);
            var sourceData = left.GetComponent<HDAdditionalCameraData>();
            var rightData = second.GetComponent<HDAdditionalCameraData>();
            if (!rightData) rightData = second.AddComponent<HDAdditionalCameraData>();
            if (sourceData) sourceData.CopyTo(rightData);
            right.depth = left.depth + .01f;
            right.enabled = true;
            CopyView();
        }

        for (int i = 0; i < 2; i++) CreateDisplay(i, shader);
        swapped = PlayerPrefs.GetInt(SwapKey) != 0;
        AssignDisplays();
        mapper.AttachWalls(this);
        UpdateTextures();

        whitewater = wave.GetComponent<ResonanceHorizon.OceanDrumWhitewater>();
        if (whitewater)
        {
            previousWhitewaterCameras = whitewater.cameras;
            whitewater.cameras = SharedWave ? new[] { left } : new[] { left, right };
        }
        motionPass = new WallMotionPass
        {
            wave = wave, left = left, right = right,
            targetColorBuffer = CustomPass.TargetBuffer.None,
            targetDepthBuffer = CustomPass.TargetBuffer.None
        };
        CustomPassVolume.RegisterGlobalCustomPass(CustomPassInjectionPoint.BeforeRendering, motionPass);
        if (right) right.gameObject.SetActive(true);
    }

    private void CreateDisplay(int index, Shader shader)
    {
        var background = new GameObject($"Wall {index + 1} output background");
        var camera = background.AddComponent<Camera>();
        camera.cullingMask = 0;
        camera.depth = (right ? right : left).depth + 1f;
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = Color.black;
        var data = background.GetComponent<HDAdditionalCameraData>();
        if (!data) data = background.AddComponent<HDAdditionalCameraData>();
        data.clearColorMode = HDAdditionalCameraData.ClearColorMode.Color;
        data.backgroundColorHDR = Color.black;
        data.volumeLayerMask = 0;
        backgrounds[index] = background;

        var ui = new GameObject($"Wall {index + 1} mapped output", typeof(RectTransform), typeof(Canvas));
        var canvas = ui.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvases[index] = canvas;
        var child = new GameObject("Mapped waves", typeof(RectTransform), typeof(RawImage));
        child.transform.SetParent(ui.transform, false);
        var rect = (RectTransform)child.transform;
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        materials[index] = OceanDrumProjectionMapper.CreateOutputMaterial(shader);
        var image = child.GetComponent<RawImage>();
        image.material = materials[index];
        image.raycastTarget = false;
        images[index] = image;
    }

    internal void SwapDisplays()
    {
        swapped = !swapped;
        PlayerPrefs.SetInt(SwapKey, swapped ? 1 : 0);
        PlayerPrefs.Save();
        AssignDisplays();
        UpdateTextures();
    }

    private void AssignDisplays()
    {
        for (int i = 0; i < 2; i++)
        {
            int target = swapped ? 2 - i : 1 + i;
            canvases[i].targetDisplay = target;
            backgrounds[i].GetComponent<Camera>().targetDisplay = target;
        }
    }

    private void LateUpdate()
    {
        if (right) CopyView();
        UpdateTextures();
        for (int i = 0; i < 2; i++) mapper.ApplyWallMaterial(materials[i], i);
    }

    private void CopyView() => right.transform.SetPositionAndRotation(left.transform.position, left.transform.rotation);

    private void UpdateTextures()
    {
        // The two mapping materials have separate transforms and mirror flags.
        // Only slot zero owns the shared texture, including during resize/teardown.
        var displays = Display.displays;
        if (displays.Length < 3) return;
        for (int i = 0; i < (SharedWave ? 1 : 2); i++)
        {
            var display = displays[canvases[i].targetDisplay];
            if (SharedWave)
            {
                // Use a stable source size even when F8 swaps the wall assignments.
                var a = displays[1];
                var b = displays[2];
                display = a.renderingWidth * a.renderingHeight >= b.renderingWidth * b.renderingHeight ? a : b;
            }
            int width = display.renderingWidth, height = display.renderingHeight;
            if (width <= 0 || height <= 0) continue;
            var previous = textures[i];
            if (previous && previous.width == width && previous.height == height) continue;
            var texture = new RenderTexture(width, height, 24, RenderTextureFormat.Default)
            { name = $"Wall {i + 1} wave image", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            (i == 0 ? left : right).targetTexture = texture;
            images[i].texture = texture;
            if (SharedWave) images[1].texture = texture;
            textures[i] = texture;
            if (previous) Destroy(previous);
        }
    }

    private void OnDestroy()
    {
        if (motionPass != null) CustomPassVolume.UnregisterGlobalCustomPass(CustomPassInjectionPoint.BeforeRendering, motionPass);
        if (whitewater) whitewater.cameras = previousWhitewaterCameras;
        if (left && left.targetTexture == textures[0]) left.targetTexture = null;
        if (right) Destroy(right.gameObject);
        for (int i = 0; i < 2; i++)
        {
            if (canvases[i]) Destroy(canvases[i].gameObject);
            if (backgrounds[i]) Destroy(backgrounds[i]);
            if (materials[i]) Destroy(materials[i]);
            if (textures[i]) Destroy(textures[i]);
        }
    }

    [Serializable]
    private sealed class WallMotionPass : CustomPass
    {
        internal Wave wave;
        internal Camera left;
        internal Camera right;

        protected override void Execute(CustomPassContext context)
        {
            var camera = context.hdCamera.camera;
            if (camera != left && camera != right) return;
            Vector4 motion = SharedWave ? wave.SharedMotion :
                wave.WallMotion(camera == left ? Wave.WallSide.Left : Wave.WallSide.Right);
            context.cmd.SetGlobalVector("_OdMotion", motion);
            context.cmd.SetGlobalFloat("_OdSprayTilt", Mathf.Clamp01(motion.x));
        }
    }
}

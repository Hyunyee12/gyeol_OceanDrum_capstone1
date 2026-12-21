using System;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

internal sealed class OceanDrumProjectionMapper : MonoBehaviour
{
    private const string PreferenceKey = "OceanDrum.FloorProjection.Quad.v1";
#if OCEANDRUM_RIGHT_WALL
    internal static readonly bool RightWallOnly = true;
#else
    internal static readonly bool RightWallOnly = false;
#endif
    private static string SingleWallKey => RightWallOnly ? WallKey(1) : PreferenceKey;
    private static readonly Vector2[] FullScreen = { Vector2.zero, Vector2.right, Vector2.one, Vector2.up };

    [Serializable]
    private sealed class SavedQuad { public Vector2[] corners; public float topMask; }

    private Vector2[] corners;
    private Vector2[] previousCorners;
    private Camera source;
    private GameObject output;
    private RenderTexture texture;
    private Material material;
    private Matrix4x4 inverse;
    private int draggedCorner = -1;
    private float topMask;
    private float previousTopMask;
    private OceanDrumTwoWallOutput walls;
    private readonly SavedQuad[] wallProfiles = new SavedQuad[2];
    private readonly Matrix4x4[] wallMatrices = new Matrix4x4[2];
    private int selectedWall;
    internal string SelectedWallName => selectedWall == 0 ? "Left" : "Right";
    public bool IsCalibrating { get; private set; }

    internal void Initialize(Camera camera, Shader shader)
    {
        source = camera;
        material = CreateOutputMaterial(shader);
        var settings = ReadProfile(SingleWallKey);
        corners = settings.corners;
        topMask = settings.topMask;
        inverse = ScreenToImage(corners);
        EnsureOutput();
    }

    internal static Material CreateOutputMaterial(Shader shader)
    {
        var output = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        if (QualitySettings.activeColorSpace == ColorSpace.Linear &&
            System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-oceanDrumProjectionSRGB") >= 0)
            output.SetFloat("_ProjectionEncodeSRGB", 1f);
        return output;
    }

    private static SavedQuad ReadProfile(string key, string fallback = "")
    {
        string saved = PlayerPrefs.GetString(key, fallback);
        if (!string.IsNullOrEmpty(saved))
        {
            try
            {
                var quad = JsonUtility.FromJson<SavedQuad>(saved);
                if (quad != null && IsValid(quad.corners))
                {
                    quad.topMask = Mathf.Clamp(quad.topMask, 0f, .8f);
                    return quad;
                }
            }
            catch (ArgumentException) { }
        }
        return new SavedQuad { corners = (Vector2[])FullScreen.Clone() };
    }

    private static string WallKey(int wall) => PreferenceKey + (wall == 0 ? ".Left" : ".Right");

    internal void AttachWalls(OceanDrumTwoWallOutput output)
    {
        ReleaseOutput();
        walls = output;
        wallProfiles[0] = ReadProfile(WallKey(0), PlayerPrefs.GetString(PreferenceKey));
        wallProfiles[1] = ReadProfile(WallKey(1));
        for (int i = 0; i < 2; i++) wallMatrices[i] = ScreenToImage(wallProfiles[i].corners);
        SelectWall(0);
        EnsureOutput();
    }

    private void SelectWall(int wall)
    {
        selectedWall = wall;
        corners = (Vector2[])wallProfiles[wall].corners.Clone();
        inverse = wallMatrices[wall];
        topMask = wallProfiles[wall].topMask;
    }

    internal void ApplyWallMaterial(Material target, int wall)
    {
        bool current = wall == selectedWall;
        ApplyMaterial(target, current ? inverse : wallMatrices[wall], current ? topMask : wallProfiles[wall].topMask,
            current && IsCalibrating, wall == 1);
    }

    private static void ApplyMaterial(Material target, Matrix4x4 matrix, float mask, bool grid, bool mirror)
    {
        target.SetVector("_MapRow0", matrix.GetRow(0));
        target.SetVector("_MapRow1", matrix.GetRow(1));
        target.SetVector("_MapRow2", matrix.GetRow(2));
        target.SetFloat("_Grid", grid ? 1f : 0f);
        target.SetFloat("_TopMask", mask);
        target.SetFloat("_MirrorX", mirror ? 1f : 0f);
    }

    internal bool HandleKeys()
    {
#if ENABLE_INPUT_SYSTEM
        var keyboard = Keyboard.current;
        if (keyboard == null) return IsCalibrating;
        bool toggle = keyboard.pKey.wasPressedThisFrame;
        bool save = keyboard.enterKey.wasPressedThisFrame || keyboard.numpadEnterKey.wasPressedThisFrame;
        bool cancel = keyboard.escapeKey.wasPressedThisFrame || keyboard.backspaceKey.wasPressedThisFrame;
        bool reset = keyboard.deleteKey.wasPressedThisFrame;
        bool trimMore = keyboard.downArrowKey.wasPressedThisFrame;
        bool trimLess = keyboard.upArrowKey.wasPressedThisFrame;
        bool nextWall = keyboard.tabKey.wasPressedThisFrame;
        bool swapWalls = keyboard.f8Key.wasPressedThisFrame;
#elif ENABLE_LEGACY_INPUT_MANAGER
        bool toggle = Input.GetKeyDown(KeyCode.P);
        bool save = Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter);
        bool cancel = Input.GetKeyDown(KeyCode.Escape) || Input.GetKeyDown(KeyCode.Backspace);
        bool reset = Input.GetKeyDown(KeyCode.Delete);
        bool trimMore = Input.GetKeyDown(KeyCode.DownArrow);
        bool trimLess = Input.GetKeyDown(KeyCode.UpArrow);
        bool nextWall = Input.GetKeyDown(KeyCode.Tab);
        bool swapWalls = Input.GetKeyDown(KeyCode.F8);
#else
        bool toggle = false, save = false, cancel = false, reset = false, trimMore = false, trimLess = false;
        bool nextWall = false, swapWalls = false;
#endif
        if (!IsCalibrating)
        {
            if (walls && nextWall) SelectWall(1 - selectedWall);
            if (walls && swapWalls) walls.SwapDisplays();
            if (!toggle) return false;
            previousCorners = (Vector2[])corners.Clone();
            previousTopMask = topMask;
            IsCalibrating = true;
        }
        else if (cancel)
        {
            corners = previousCorners;
            topMask = previousTopMask;
            EndCalibration();
        }
        else if (toggle || save)
        {
            var profile = new SavedQuad { corners = (Vector2[])corners.Clone(), topMask = topMask };
            if (walls)
            {
                wallProfiles[selectedWall] = profile;
                wallMatrices[selectedWall] = inverse;
            }
            PlayerPrefs.SetString(walls ? WallKey(selectedWall) : SingleWallKey, JsonUtility.ToJson(profile));
            PlayerPrefs.Save();
            EndCalibration();
        }
        else if (reset)
        {
            corners = (Vector2[])FullScreen.Clone();
            topMask = 0f;
            inverse = ScreenToImage(corners);
        }
        else if (trimMore || trimLess)
        {
            topMask = Mathf.Clamp(topMask + (trimMore ? .02f : -.02f), 0f, .8f);
        }
        EnsureOutput();
        return true;
    }

    private void EndCalibration()
    {
        IsCalibrating = false;
        draggedCorner = -1;
        inverse = ScreenToImage(corners);
    }

    private void LateUpdate()
    {
        if (texture && (texture.width != Screen.width || texture.height != Screen.height)) EnsureOutput();
    }

    private void EnsureOutput()
    {
        if (!source) return;
        bool identity = true;
        for (int i = 0; i < 4; i++) identity &= corners[i] == FullScreen[i];
        if (!RightWallOnly && !walls && !IsCalibrating && identity && topMask <= 0f)
        {
            ReleaseOutput();
            return;
        }

        if (!output)
        {
            output = new GameObject("Projection Output");
            output.SetActive(false);
            var camera = output.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.black;
            camera.cullingMask = 0;
            camera.depth = source.depth + 1f;
            camera.targetDisplay = source.targetDisplay;
            var hdrp = output.GetComponent<HDAdditionalCameraData>();
            if (!hdrp) hdrp = output.AddComponent<HDAdditionalCameraData>();
            hdrp.clearColorMode = HDAdditionalCameraData.ClearColorMode.Color;
            hdrp.backgroundColorHDR = Color.black;
            hdrp.volumeLayerMask = 0;
            output.SetActive(true);
        }
        if (walls) return;
        int width = Mathf.Max(1, Screen.width), height = Mathf.Max(1, Screen.height);
        if (texture && texture.width == width && texture.height == height) return;
        var previous = texture;
        texture = new RenderTexture(width, height, 24, RenderTextureFormat.Default)
        { name = "OceanDrum Projection", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
        source.targetTexture = texture;
        if (previous) Destroy(previous);
    }

    private void OnGUI()
    {
        var preview = walls ? walls.GetTexture(selectedWall) : texture;
        if (!preview || !material) return;
        int previousDepth = GUI.depth;
        GUI.depth = 100;
        Vector2 screen = new Vector2(Screen.width, Screen.height);
        if (IsCalibrating) ReadPointer(screen);
        if (Event.current.type == EventType.Repaint)
        {
            ApplyMaterial(material, inverse, topMask, IsCalibrating, walls ? selectedWall == 1 : RightWallOnly);
            // IMGUI can leave sRGB writes disabled on the player backbuffer.
            bool previousWrite = GL.sRGBWrite;
            try
            {
                GL.sRGBWrite = QualitySettings.activeColorSpace == ColorSpace.Linear;
                Graphics.DrawTexture(new Rect(Vector2.zero, screen), preview, material, 0);
            }
            finally
            {
                GL.sRGBWrite = previousWrite;
            }
        }
        if (!IsCalibrating)
        {
            GUI.depth = previousDepth;
            return;
        }

        float helpY = screen.y - 79f;
        GUI.Box(new Rect(25f, helpY, Mathf.Min(575f, screen.x - 50f), 55f), GUIContent.none);
        string wall = walls ? $"{SelectedWallName}  |  " : "";
        GUI.Label(new Rect(37f, helpY + 4f, 550f, 21f), $"{wall}Drag corners 1–4    ↓ / ↑: top mask {topMask:P0}");
        GUI.Label(new Rect(37f, helpY + 25f, 550f, 21f), "Enter / P: save    Esc: cancel    Delete: reset mapping");
        for (int i = 0; i < 4; i++)
        {
            Vector2 p = Vector2.Scale(corners[i], screen);
            p.x = Mathf.Clamp(p.x, 12f, screen.x - 12f);
            p.y = Mathf.Clamp(p.y, 12f, screen.y - 12f);
            GUI.Box(new Rect(p.x - 12f, p.y - 12f, 24f, 24f), (i + 1).ToString());
        }
        GUI.depth = previousDepth;
    }

    internal Rect HudArea()
    {
        float width = Screen.width, height = Screen.height;
        if (!texture || walls) return new Rect(0f, 0f, width, height);
        float left = Mathf.Max(corners[0].x, corners[3].x) * width;
        float right = Mathf.Min(corners[1].x, corners[2].x) * width;
        float top = Mathf.Max(topMask, Mathf.Max(corners[0].y, corners[1].y)) * height;
        float bottom = Mathf.Min(corners[2].y, corners[3].y) * height;
        return new Rect(left, top, Mathf.Max(0f, right - left), Mathf.Max(0f, bottom - top));
    }

    private void ReadPointer(Vector2 screen)
    {
        var e = Event.current;
        if (e.button != 0) return;
        if (e.type == EventType.MouseDown)
        {
            float best = 32f * 32f;
            for (int i = 0; i < 4; i++)
            {
                float distance = (e.mousePosition - Vector2.Scale(corners[i], screen)).sqrMagnitude;
                if (distance > best) continue;
                best = distance;
                draggedCorner = i;
            }
        }
        if (draggedCorner < 0) return;
        if (e.type == EventType.MouseDrag)
        {
            Vector2 old = corners[draggedCorner];
            corners[draggedCorner] = new Vector2(Mathf.Clamp01(e.mousePosition.x / screen.x), Mathf.Clamp01(e.mousePosition.y / screen.y));
            if (IsValid(corners)) inverse = ScreenToImage(corners);
            else corners[draggedCorner] = old;
            e.Use();
        }
        else if (e.type == EventType.MouseUp)
        {
            draggedCorner = -1;
            e.Use();
        }
    }

    private static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;

    private static bool IsValid(Vector2[] quad)
    {
        if (quad == null || quad.Length != 4) return false;
        for (int i = 0; i < 4; i++)
        {
            Vector2 a = quad[i], b = quad[(i + 1) % 4], c = quad[(i + 2) % 4];
            if (!(a.x >= 0f && a.x <= 1f && a.y >= 0f && a.y <= 1f) || Cross(b - a, c - b) < .002f) return false;
        }
        return true;
    }

    internal static Matrix4x4 ScreenToImage(Vector2[] quad)
    {
        Vector2 a = quad[0], b = quad[1], c = quad[2], d = quad[3];
        Vector2 edge1 = b - c, edge2 = d - c, k = a - b + c - d;
        float determinant = Cross(edge1, edge2);
        float g = Cross(k, edge2) / determinant;
        float h = Cross(edge1, k) / determinant;
        var imageToScreen = Matrix4x4.identity;
        imageToScreen.SetRow(0, new Vector4(b.x * (1f + g) - a.x, d.x * (1f + h) - a.x, a.x, 0f));
        imageToScreen.SetRow(1, new Vector4(b.y * (1f + g) - a.y, d.y * (1f + h) - a.y, a.y, 0f));
        imageToScreen.SetRow(2, new Vector4(g, h, 1f, 0f));
        return imageToScreen.inverse;
    }

    private void ReleaseOutput()
    {
        if (texture)
        {
            if (source && source.targetTexture == texture) source.targetTexture = null;
            Destroy(texture);
            texture = null;
        }
        if (output)
        {
            output.SetActive(false);
            Destroy(output);
            output = null;
        }
    }

    private void OnDestroy()
    {
        ReleaseOutput();
        if (material) Destroy(material);
    }
}

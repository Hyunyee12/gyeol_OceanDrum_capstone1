using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

[RequireComponent(typeof(OceanDrumClipDirector))]
public class OceanDrumClipTestKeys : MonoBehaviour
{
    private OceanDrumClipDirector director;

    private void Awake()
    {
        director = GetComponent<OceanDrumClipDirector>();
    }

    private void Update()
    {
#if ENABLE_INPUT_SYSTEM
        var keyboard = Keyboard.current;
        if (keyboard == null) return;
        if (keyboard.digit1Key.wasPressedThisFrame) director.SetLevel(0);
        if (keyboard.digit2Key.wasPressedThisFrame) director.SetLevel(1);
        if (keyboard.digit3Key.wasPressedThisFrame) director.SetLevel(2);
#elif ENABLE_LEGACY_INPUT_MANAGER
        if (Input.GetKeyDown(KeyCode.Alpha1)) director.SetLevel(0);
        if (Input.GetKeyDown(KeyCode.Alpha2)) director.SetLevel(1);
        if (Input.GetKeyDown(KeyCode.Alpha3)) director.SetLevel(2);
#endif
    }
}

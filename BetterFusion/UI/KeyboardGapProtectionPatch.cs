using BetterFusion.Core;
using HarmonyLib;
using LabFusion.Marrow.Proxies;
using LabFusion.Menu;
using UnityEngine;
using UnityEngine.UI;

namespace BetterFusion.UI;

public static class KeyboardGapProtectionPatch
{
    private static bool _installed;
    private static readonly HashSet<int> PatchedKeyColliders = new();
    private static GameObject? _cachedKeyboardObj;

    public static void Install(HarmonyLib.Harmony harmony)
    {
        if (_installed)
        {
            return;
        }

        _installed = true;

        try
        {
            var kbAwake = AccessTools.Method(typeof(Keyboard), "Awake");
            if (kbAwake != null)
            {
                harmony.Patch(kbAwake, postfix: new HarmonyMethod(typeof(KeyboardGapProtectionPatch), nameof(KeyboardAwakePostfix)));
            }

            var kbOpen = AccessTools.Method(typeof(Keyboard), nameof(Keyboard.Open));
            if (kbOpen != null)
            {
                harmony.Patch(kbOpen, postfix: new HarmonyMethod(typeof(KeyboardGapProtectionPatch), nameof(KeyboardOpenPostfix)));
            }

            BetterFusionLogger.Info("KeyboardGapProtectionPatch installed.");
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Warn($"KeyboardGapProtectionPatch hook warning: {ex.Message}");
        }
    }

    public static void Tick()
    {
        if (_cachedKeyboardObj != null && _cachedKeyboardObj.activeInHierarchy &&
            BetterFusionConfig.Instance.EnableKeyboardGapProtection)
        {
            // Periodically verify newly pooled or activated keyboard buttons have padded hitboxes
            PadKeyboardButtons(_cachedKeyboardObj);
        }
    }

    private static void KeyboardAwakePostfix(Keyboard __instance)
    {
        if (__instance != null)
        {
            ApplyToKeyboard(__instance.gameObject);
        }
    }

    private static void KeyboardOpenPostfix(Keyboard __instance)
    {
        if (__instance != null)
        {
            ApplyToKeyboard(__instance.gameObject);
        }
    }

    public static void ApplyToKeyboard(GameObject? keyboardObj)
    {
        if (keyboardObj == null)
        {
            return;
        }

        _cachedKeyboardObj = keyboardObj;

        if (!BetterFusionConfig.Instance.EnableKeyboardGapProtection)
        {
            return;
        }

        try
        {
            EnsureGapAbsorbingBackdrop(keyboardObj);
            PadKeyboardButtons(keyboardObj);
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Warn($"Error protecting keyboard gaps: {ex.Message}");
        }
    }

    private static void EnsureGapAbsorbingBackdrop(GameObject keyboardObj)
    {
        // 1. Expand background_Collider to cover the entire 700x400 keyboard + raised rows_Main (+50y) so rays never pass between keys
        var bgColliderTr = keyboardObj.transform.Find("background_Collider");
        if (bgColliderTr != null)
        {
            var box = bgColliderTr.GetComponent<BoxCollider>();
            if (box != null)
            {
                box.enabled = true;
                box.isTrigger = true;
                box.size = new Vector3(820f, 520f, 24f);
                box.center = new Vector3(0f, 16f, 2f);
            }

            // Ensure graphic raycast + non-closing Button absorb UI clicks inside gaps
            var blockerImg = bgColliderTr.GetComponent<Image>() ?? bgColliderTr.gameObject.AddComponent<Image>();
            blockerImg.color = new Color(0f, 0f, 0f, 0.002f);
            blockerImg.raycastTarget = true;

            var blockerBtn = bgColliderTr.GetComponent<Button>() ?? bgColliderTr.gameObject.AddComponent<Button>();
            blockerBtn.transition = Selectable.Transition.None;
        }

        // 2. Ensure image_Background also blocks GraphicRaycaster passthrough
        var imgBg = keyboardObj.transform.Find("image_Background")?.GetComponent<Image>();
        if (imgBg != null)
        {
            imgBg.raycastTarget = true;
        }
    }

    private static void PadKeyboardButtons(GameObject keyboardObj)
    {
        float pad = BetterFusionConfig.Instance.KeyboardHitboxPaddingPx;
        if (pad <= 0.1f)
        {
            return;
        }

        var keys = keyboardObj.GetComponentsInChildren<KeyboardButton>(true);
        foreach (var key in keys)
        {
            if (key == null)
            {
                continue;
            }

            var collider = key.GetComponent<BoxCollider>();
            if (collider == null)
            {
                continue;
            }

            int id = collider.GetInstanceID();
            if (!PatchedKeyColliders.Add(id))
            {
                continue;
            }

            var size = collider.size;
            collider.size = new Vector3(
                Mathf.Max(size.x + pad, 52f),
                Mathf.Max(size.y + pad, 52f),
                Mathf.Max(size.z, 10f));
        }
    }
}

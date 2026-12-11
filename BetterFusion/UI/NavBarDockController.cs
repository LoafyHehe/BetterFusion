using BetterFusion.Core;
using UnityEngine;
using UnityEngine.UI;

namespace BetterFusion.UI;

public static class NavBarDockController
{
    private static GameObject? _menuRoot;
    private static GameObject? _toolbarObj;
    private static RectTransform? _toolbarRect;
    private static BoxCollider? _toolbarCollider;

    private static Vector2 _defaultAnchoredPos;
    private static Vector2 _defaultSizeDelta;
    private static Vector3 _defaultColliderSize;
    private static bool _hasDefaults;

    private static NavBarDockPosition? _lastAppliedDock;
    private static int _lastChildCount = -1;

    public static void Initialize()
    {
        // Hooked via FusionMenuDiscovery callbacks
    }

    public static void AttachToMenu(GameObject menuRoot)
    {
        _menuRoot = menuRoot;
        var popups = menuRoot.transform.Find("Popups");
        var toolbar = popups != null ? popups.Find("grid_Toolbar") : null;
        if (toolbar != null)
        {
            AttachToToolbar(toolbar.gameObject);
        }
    }

    public static void AttachToToolbar(GameObject toolbarObj)
    {
        _toolbarObj = toolbarObj;
        _toolbarRect = toolbarObj.GetComponent<RectTransform>();

        var colliderTr = toolbarObj.transform.Find("Collider");
        _toolbarCollider = colliderTr != null ? colliderTr.GetComponent<BoxCollider>() : null;

        if (!_hasDefaults && _toolbarRect != null)
        {
            _defaultAnchoredPos = _toolbarRect.anchoredPosition;
            _defaultSizeDelta = _toolbarRect.sizeDelta;
            _defaultColliderSize = _toolbarCollider != null ? _toolbarCollider.size : new Vector3(1800f, 110f, 5f);
            _hasDefaults = true;
        }

        _lastAppliedDock = null;
        ApplyCurrentDock();
    }

    public static void Tick()
    {
        if (_toolbarObj == null || !_toolbarObj.activeInHierarchy)
        {
            return;
        }

        int childCount = _toolbarObj.transform.childCount;
        var currentDock = BetterFusionConfig.Instance.NavBarDock;

        if (_lastAppliedDock != currentDock || _lastChildCount != childCount)
        {
            ApplyCurrentDock();
        }
    }

    public static void ApplyCurrentDock()
    {
        if (_toolbarObj == null || _toolbarRect == null)
        {
            return;
        }

        var dock = BetterFusionConfig.Instance.NavBarDock;

        try
        {
            int activeButtons = CountActiveToolbarButtons(_toolbarObj.transform);

            if (dock == NavBarDockPosition.Top)
            {
                EnsureHorizontalLayout(_toolbarObj);

                var fitter = _toolbarObj.GetComponent<ContentSizeFitter>();
                if (fitter != null)
                {
                    fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
                    fitter.verticalFit = ContentSizeFitter.FitMode.Unconstrained;
                }

                _toolbarRect.anchorMin = new Vector2(0.5f, 0.5f);
                _toolbarRect.anchorMax = new Vector2(0.5f, 0.5f);
                _toolbarRect.pivot = new Vector2(0.5f, 0.5f);
                _toolbarRect.anchoredPosition = _defaultAnchoredPos;
                _toolbarRect.sizeDelta = new Vector2(_defaultSizeDelta.x, 110f);

                if (_toolbarCollider != null)
                {
                    _toolbarCollider.size = new Vector3(Mathf.Max(_defaultColliderSize.x, activeButtons * 80f + 120f), 110f, 5f);
                }

                ShiftMenuPagesHorizontal(0f);
            }
            else
            {
                EnsureVerticalLayout(_toolbarObj);

                var fitter = _toolbarObj.GetComponent<ContentSizeFitter>();
                if (fitter != null)
                {
                    fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
                    fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
                }

                float sideX = dock == NavBarDockPosition.Left ? -455f : 455f;
                _toolbarRect.anchorMin = new Vector2(0.5f, 0.5f);
                _toolbarRect.anchorMax = new Vector2(0.5f, 0.5f);
                _toolbarRect.pivot = new Vector2(0.5f, 0.5f);
                _toolbarRect.anchoredPosition = new Vector2(sideX, 0f);
                _toolbarRect.sizeDelta = new Vector2(110f, _defaultSizeDelta.y);

                if (_toolbarCollider != null)
                {
                    float height = Mathf.Max(520f, activeButtons * 78f + 90f);
                    _toolbarCollider.size = new Vector3(110f, height, 5f);
                }

                // Keep central pages centered & unobstructed while giving clear margin near the docked rail
                ShiftMenuPagesHorizontal(dock == NavBarDockPosition.Left ? 24f : -24f);
            }

            LayoutRebuilder.ForceRebuildLayoutImmediate(_toolbarRect);
            _lastAppliedDock = dock;
            _lastChildCount = _toolbarObj.transform.childCount;
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Warn($"NavBarDockController failed applying dock '{dock}': {ex.Message}");
        }
    }

    private static void EnsureHorizontalLayout(GameObject toolbarObj)
    {
        var vert = toolbarObj.GetComponent<VerticalLayoutGroup>();
        if (vert != null)
        {
            UnityEngine.Object.DestroyImmediate(vert);
        }

        var horiz = toolbarObj.GetComponent<HorizontalLayoutGroup>() ?? toolbarObj.AddComponent<HorizontalLayoutGroup>();
        horiz.padding = new RectOffset(30, 30, 0, 0);
        horiz.spacing = 25f;
        SetMiddleCenterAlignment(horiz);
        horiz.childControlWidth = false;
        horiz.childControlHeight = false;
        horiz.childForceExpandWidth = true;
        horiz.childForceExpandHeight = true;
    }

    private static void EnsureVerticalLayout(GameObject toolbarObj)
    {
        var horiz = toolbarObj.GetComponent<HorizontalLayoutGroup>();
        if (horiz != null)
        {
            UnityEngine.Object.DestroyImmediate(horiz);
        }

        var vert = toolbarObj.GetComponent<VerticalLayoutGroup>() ?? toolbarObj.AddComponent<VerticalLayoutGroup>();
        vert.padding = new RectOffset(0, 0, 28, 28);
        vert.spacing = 22f;
        SetMiddleCenterAlignment(vert);
        vert.childControlWidth = false;
        vert.childControlHeight = false;
        vert.childForceExpandWidth = true;
        vert.childForceExpandHeight = true;
    }

    private static System.Reflection.PropertyInfo? _childAlignmentProp;
    private static object? _middleCenterValue;

    private static void SetMiddleCenterAlignment(LayoutGroup group)
    {
        try
        {
            _childAlignmentProp ??= typeof(LayoutGroup).GetProperty("childAlignment");
            if (_childAlignmentProp == null)
            {
                return;
            }

            _middleCenterValue ??= Enum.Parse(_childAlignmentProp.PropertyType, "MiddleCenter");
            _childAlignmentProp.SetValue(group, _middleCenterValue);
        }
        catch
        {
            // Preserve existing alignment if TextRenderingModule enum is unavailable
        }
    }

    private static void ShiftMenuPagesHorizontal(float offsetX)
    {
        if (_menuRoot == null)
        {
            return;
        }

        var rootTransform = _menuRoot.transform;
        for (int i = 0; i < rootTransform.childCount; i++)
        {
            var child = rootTransform.GetChild(i);
            if (!child.name.StartsWith("page_", StringComparison.Ordinal))
            {
                continue;
            }

            if (child is RectTransform rt)
            {
                var pos = rt.anchoredPosition;
                rt.anchoredPosition = new Vector2(offsetX, pos.y);
            }
        }
    }

    private static int CountActiveToolbarButtons(Transform toolbarTransform)
    {
        int count = 0;
        for (int i = 0; i < toolbarTransform.childCount; i++)
        {
            var child = toolbarTransform.GetChild(i);
            if (child.gameObject.activeSelf && child.name.StartsWith("button_", StringComparison.OrdinalIgnoreCase))
            {
                count++;
            }
        }

        return Math.Max(count, 1);
    }
}

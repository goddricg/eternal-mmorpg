using System;
using System.Collections.Generic;
using Eternal.Shared;
using UnityEngine;

// Minimal Prototype Inventory Grid UI (Phase 007-F SAN Design Gate A-F: toggle 'I', 20 slots, icons, quantities, tooltip).
internal sealed class InventoryUI
{
    private const int Columns = 4;
    private const float SlotW = 68f;
    private const float SlotH = 62f;
    private const float Gap = 6f;

    public bool IsOpen { get; set; }

    public Rect PanelRect
    {
        get
        {
            float w = 318f;
            float h = 442f;
            float x = Mathf.Max(12f, Screen.width - w - 12f);
            float y = 12f;
            return new Rect(x, y, w, h);
        }
    }

    public bool IsPointerOver(Vector2 screenBottomUp)
    {
        if (!IsOpen) return false;
        Vector2 topDown = new Vector2(screenBottomUp.x, Screen.height - screenBottomUp.y);
        return PanelRect.Contains(topDown);
    }

    private GUIStyle cachedTipStyle;

    public void Draw(
        int capacity,
        long revision,
        IReadOnlyDictionary<int, InventorySlotSnapshot> slots,
        IReadOnlyDictionary<string, Sprite> icons,
        string feedback,
        bool feedbackActive,
        Action onRefresh,
        Font customFont = null)
    {
        if (!IsOpen) return;

        Rect panel = PanelRect;
        GUI.Box(panel, "");

        int safeCap = Mathf.Clamp(capacity > 0 ? capacity : InventoryConstants.DefaultCapacity, 1, InventoryConstants.MaxCapacity);
        GUI.Label(new Rect(panel.x + 12f, panel.y + 8f, 175f, 22f), $"Inventory  ({slots.Count}/{safeCap})  r{revision}");

        if (GUI.Button(new Rect(panel.x + panel.width - 96f, panel.y + 7f, 56f, 22f), "Sync"))
            onRefresh?.Invoke();
        if (GUI.Button(new Rect(panel.x + panel.width - 34f, panel.y + 7f, 24f, 22f), "X"))
            IsOpen = false;

        int rows = Mathf.CeilToInt((float)safeCap / Columns);
        int displaySlots = Mathf.Min(safeCap, Columns * 5);
        InventorySlotSnapshot hoveredSlot = null;
        Vector2 mouseGui = Event.current != null ? Event.current.mousePosition : Vector2.zero;

        float gridStartX = panel.x + 14f;
        float gridStartY = panel.y + 36f;

        for (int i = 0; i < displaySlots; i++)
        {
            int col = i % Columns;
            int row = i / Columns;
            Rect r = new Rect(
                gridStartX + col * (SlotW + Gap),
                gridStartY + row * (SlotH + Gap),
                SlotW,
                SlotH);

            GUI.Box(r, "");
            if (slots.TryGetValue(i, out var slot))
            {
                if (icons != null && icons.TryGetValue(slot.ItemDefinitionId, out var sprite) && sprite != null && sprite.texture != null)
                {
                    Rect iconRect = new Rect(r.x + (SlotW - 34f) * 0.5f, r.y + 6f, 34f, 34f);
                    GUI.DrawTexture(iconRect, sprite.texture);
                }

                string shortName = slot.ItemDefinitionId.Length > 9
                    ? slot.ItemDefinitionId.Replace("TestMaterial_", "Mat")
                    : slot.ItemDefinitionId;
                GUI.Label(new Rect(r.x + 4f, r.y + 40f, 38f, 18f), shortName);
                GUI.Label(new Rect(r.x + SlotW - 28f, r.y + 40f, 24f, 18f), $"x{slot.Quantity}");

                if (r.Contains(mouseGui))
                    hoveredSlot = slot;
            }
            else
            {
                Color prev = GUI.contentColor;
                GUI.contentColor = new Color(0.55f, 0.6f, 0.65f, 0.6f);
                GUI.Label(new Rect(r.x + 6f, r.y + 4f, 26f, 18f), (i + 1).ToString());
                GUI.contentColor = prev;
            }
        }

        // Tooltip & Feedback Box at bottom of Inventory panel
        float infoY = gridStartY + Mathf.Min(5, rows) * (SlotH + Gap) + 4f;
        Rect tipRect = new Rect(panel.x + 12f, infoY, panel.width - 24f, 58f);
        GUI.Box(tipRect, "");

        if (hoveredSlot != null && ItemCatalog.TryGet(hoveredSlot.ItemDefinitionId, out var def))
        {
            GUI.Label(new Rect(tipRect.x + 8f, tipRect.y + 4f, tipRect.width - 16f, 20f),
                $"{def.DisplayName} [{def.Category}]  ({hoveredSlot.Quantity}/{def.MaxStackSize})");
            GUI.Label(new Rect(tipRect.x + 8f, tipRect.y + 22f, tipRect.width - 16f, 32f),
                def.Description);
        }
        else if (feedbackActive && !string.IsNullOrEmpty(feedback))
        {
            if (cachedTipStyle == null)
                cachedTipStyle = new GUIStyle(GUI.skin.label) { wordWrap = true, fontSize = 12 };
            if (customFont != null && cachedTipStyle.font != customFont)
                cachedTipStyle.font = customFont;
            GUI.Label(new Rect(tipRect.x + 8f, tipRect.y + 8f, tipRect.width - 16f, 40f), feedback, cachedTipStyle);
        }
        else
        {
            GUI.Label(new Rect(tipRect.x + 8f, tipRect.y + 8f, tipRect.width - 16f, 40f),
                "Hover slot for details.\nClick ground loot (1.8u range) to pick up.");
        }
    }
}

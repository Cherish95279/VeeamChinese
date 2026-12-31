using System;
using System.Drawing;
using System.Runtime.CompilerServices;
using System.Windows.Forms;

internal static class ScheduleComboTranslation
{
    private static readonly ConditionalWeakTable<ComboBox, object> attached =
        new ConditionalWeakTable<ComboBox, object>();

    internal static bool Apply(object control)
    {
        var combo = control as ComboBox;
        if (combo == null) return false;
        if (!IsScheduleSelector(combo) && !IsIntervalSelector(combo)) return false;

        // The vendor uses the native text for FindString and reads the selected
        // model object when saving. Localize pixels only, including the closed view.
        if (combo.DropDownStyle == ComboBoxStyle.DropDownList)
        {
            object marker;
            if (!attached.TryGetValue(combo, out marker) || combo.DrawMode != DrawMode.OwnerDrawFixed)
            {
                bool handlerAdded=false;
                DrawMode previous=combo.DrawMode;
                try
                {
                    if (!attached.TryGetValue(combo, out marker))
                    {
                        combo.DrawItem += DrawItem;
                        handlerAdded=true;
                        attached.Add(combo, new object());
                    }
                    combo.DrawMode = DrawMode.OwnerDrawFixed;
                    combo.Invalidate();
                }
                catch
                {
                    if (handlerAdded)combo.DrawItem -= DrawItem;
                    try{combo.DrawMode=previous;}catch{}
                    if (handlerAdded)attached.Remove(combo);
                    throw;
                }
            }
        }
        return true;
    }

    private static bool IsScheduleSelector(ComboBox combo)
    {
        for (var type = combo.GetType(); type != null; type = type.BaseType)
            if (type.FullName == "Veeam.Backup.UI.Schedule.ScheduleComboBox") return true;
        return false;
    }

    private static bool IsIntervalSelector(ComboBox combo)
    {
        if (combo.Name != "_cmbTimeUnits") return false;
        for (Control parent = combo.Parent; parent != null; parent = parent.Parent)
            if (parent.GetType().FullName == "Veeam.EndPoint.Backup.UI.TimeUnitCtrl") return true;
        return false;
    }

    internal static string DisplayText(string original)
    {
        switch (original)
        {
            case "Everyday": return "每天";
            case "On week-days": return "工作日";
            case "On these days": return "指定日期";
            case "Minute": return "分钟";
            case "Hour": return "小时";
            case "Day":
            case "日": return "天";
            default: return StartupHook.TranslateDisplay(original);
        }
    }

    private static void DrawItem(object sender, DrawItemEventArgs args)
    {
        var combo = (ComboBox)sender;
        args.DrawBackground();
        if (args.Index >= 0 && args.Index < combo.Items.Count)
        {
            var color = combo.Enabled ? args.ForeColor : SystemColors.GrayText;
            TextRenderer.DrawText(args.Graphics, DisplayText(combo.GetItemText(combo.Items[args.Index])),
                args.Font ?? combo.Font, args.Bounds, color,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        }
        args.DrawFocusRectangle();
    }
}

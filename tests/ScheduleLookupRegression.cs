using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

internal static class ScheduleLookupRegression
{
    [STAThread]
    private static int Main(string[] args)
    {
        const string vendor = @"C:\Program Files\Veeam\Endpoint Backup";
        AppDomain.CurrentDomain.AssemblyResolve += (sender, e) =>
        {
            string path = Path.Combine(vendor, new AssemblyName(e.Name).Name + ".dll");
            return File.Exists(path) ? Assembly.LoadFrom(path) : null;
        };
        try
        {
            var hook = Assembly.LoadFrom(args[0]).GetType("StartupHook", true);
            var type = Assembly.LoadFrom(Path.Combine(vendor, "Veeam.EndPoint.Backup.dll"))
                .GetType("Veeam.EndPoint.Backup.UI.DesktopPeriodicallyScheduleCtrl", true);
            using (var schedule = (Control)Activator.CreateInstance(type))
            {
                var combo = (ComboBox)type.GetField("_cmbDailyKind", BindingFlags.Instance | BindingFlags.NonPublic)
                    .GetValue(schedule);
                var handle = combo.Handle;
                hook.GetMethod("WalkForms", BindingFlags.NonPublic | BindingFlags.Static)
                    .Invoke(null, new object[] { schedule, new HashSet<object>() });
                var init = type.GetMethod("Init");
                var kinds = init.GetParameters()[2].ParameterType;
                var compMode = init.GetParameters()[5].ParameterType;
                string[] captions = { "Everyday", "On week-days", "On these days" };
                string[] translations = { "每天", "工作日", "指定日期" };
                for (int index = 0; index < captions.Length; index++)
                {
                    var kind = Enum.ToObject(kinds, index);
                    init.Invoke(schedule, new object[] { true, new[] { DayOfWeek.Monday }, kind, DateTime.Today.AddHours(22), true, Enum.ToObject(compMode, 0) });
                    if (!Equals(type.GetProperty("DailyKinds").GetValue(schedule, null), kind))
                        throw new InvalidOperationException("The daily schedule selection was not preserved.");
                    CheckRendering(combo, captions[index], translations[index]);
                    combo.DrawMode = DrawMode.Normal; // simulate a vendor reinitialization
                    hook.GetMethod("WalkForms", BindingFlags.NonPublic | BindingFlags.Static)
                        .Invoke(null, new object[] { schedule, new HashSet<object>() });
                    if (combo.DrawMode != DrawMode.OwnerDrawFixed)
                        throw new InvalidOperationException("Schedule drawing was not reattached after vendor reset.");
                }
                Console.WriteLine("PASS: all three schedule options render Chinese and round-trip through the original control.");
            }
            var unitsType = type.Assembly.GetType("Veeam.EndPoint.Backup.UI.TimeUnitCtrl", true);
            using (var units = (Control)Activator.CreateInstance(unitsType))
            {
                var combo = (ComboBox)unitsType.GetField("_cmbTimeUnits", BindingFlags.Instance | BindingFlags.NonPublic)
                    .GetValue(units);
                var unitType = unitsType.GetMethod("GetTimeUnit").ReturnType;
                var init = unitsType.GetMethod("Init", new[] { unitType.MakeArrayType(), unitType });
                string[] names = { "Minute", "Hour", "Day" };
                string[] translations = { "分钟", "小时", "天" };
                var allowed = Array.CreateInstance(unitType, names.Length);
                for (int i = 0; i < names.Length; i++) allowed.SetValue(Enum.Parse(unitType, names[i]), i);
                for (int i = 0; i < names.Length; i++)
                {
                    var unit = allowed.GetValue(i);
                    init.Invoke(units, new object[] { allowed, unit });
                    hook.GetMethod("WalkForms", BindingFlags.NonPublic | BindingFlags.Static)
                        .Invoke(null, new object[] { units, new HashSet<object>() });
                    var original = combo.GetItemText(combo.SelectedItem);
                    if (!Equals(unitsType.GetMethod("GetTimeUnit").Invoke(units, null), unit) ||
                        (original != names[i] && !(names[i] == "Day" && original == "日")))
                        throw new InvalidOperationException("Unexpected interval selection: " + original);
                    CheckRendering(combo, original, translations[i]);
                }
                Console.WriteLine("PASS: minute, hour and day render Chinese and preserve the original time units.");
            }
            var folderType = type.Assembly.GetType("Veeam.EndPoint.Backup.UI.LocalFolderCtrl", true);
            using (var folder = (Control)Activator.CreateInstance(folderType))
            {
                hook.GetMethod("WalkForms", BindingFlags.NonPublic | BindingFlags.Static)
                    .Invoke(null, new object[] { folder, new HashSet<object>() });
                var link = (Control)folderType.GetField("_lnkMapBackup", BindingFlags.Instance | BindingFlags.NonPublic)
                    .GetValue(folder);
                if (link.Text != "关联已有备份")
                    throw new InvalidOperationException("Unexpected local backup link translation: " + link.Text);
                Console.WriteLine("PASS: vendor Local Storage link displays 关联已有备份.");
            }
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error.GetBaseException().Message);
            return 1;
        }
    }

    private static void CheckRendering(ComboBox combo, string original, string translation)
    {
        int index = combo.FindStringExact(original);
        if (index < 0 || combo.DrawMode != DrawMode.OwnerDrawFixed || combo.SelectedIndex != index ||
            combo.GetItemText(combo.Items[index]) != original)
            throw new InvalidOperationException("Native combo lookup or selection failed: " + original);
        var draw = typeof(ComboBox).GetMethod("OnDrawItem", BindingFlags.Instance | BindingFlags.NonPublic);
        var bounds = new Rectangle(0, 0, 220, 28);
        var flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                    TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
        foreach (var state in new[] { DrawItemState.None, DrawItemState.ComboBoxEdit })
        using (var actual = new Bitmap(bounds.Width, bounds.Height))
        using (var expected = new Bitmap(bounds.Width, bounds.Height))
        using (var a = Graphics.FromImage(actual))
        using (var e = Graphics.FromImage(expected))
        {
            draw.Invoke(combo, new object[] { new DrawItemEventArgs(a, combo.Font, bounds, index, state, Color.Black, Color.White) });
            e.Clear(Color.White);
            TextRenderer.DrawText(e, translation, combo.Font, bounds, combo.Enabled ? Color.Black : SystemColors.GrayText, flags);
            for (int y = 0; y < bounds.Height; y++)
                for (int x = 0; x < bounds.Width; x++)
                    if (actual.GetPixel(x, y) != expected.GetPixel(x, y))
                        throw new InvalidOperationException("Chinese rendering differed: " + original + " => " + translation);
        }
    }
}

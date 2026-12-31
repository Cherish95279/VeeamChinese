using System;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Reflection;

internal static class StartupHookLoadFixture
{
    private static int Main()
    {
        Console.WriteLine("FIXTURE_PID=" + Process.GetCurrentProcess().Id);
        Console.WriteLine("UI_CULTURE=" + CultureInfo.CurrentUICulture.Name);

        Type hookType = AppDomain.CurrentDomain.GetAssemblies()
            .Select(assembly => assembly.GetType("StartupHook", false))
            .FirstOrDefault(type => type != null);
        if (hookType == null)
        {
            Console.Error.WriteLine("StartupHook assembly was not loaded.");
            return 2;
        }

        MethodInfo translate = hookType.GetMethod(
            "TranslateDisplay",
            BindingFlags.Static | BindingFlags.NonPublic);
        if (translate == null)
        {
            Console.Error.WriteLine("TranslateDisplay was not found.");
            return 3;
        }

        string translated = translate.Invoke(null, new object[] { "New Backup Job" }) as string;
        Console.WriteLine("TRANSLATED=" + translated);
        if (!string.Equals(CultureInfo.CurrentUICulture.Name, "zh-CN", StringComparison.OrdinalIgnoreCase))
        {
            Console.Error.WriteLine("The startup hook did not set the UI culture.");
            return 4;
        }
        if (translated != "\u65b0\u5efa\u5907\u4efd\u4efb\u52a1")
        {
            Console.Error.WriteLine("The startup hook dictionary was not loaded correctly.");
            return 5;
        }

        Type scheduleTranslationType = hookType.Assembly.GetType("ScheduleComboTranslation", true);
        MethodInfo displayText = scheduleTranslationType.GetMethod(
            "DisplayText",
            BindingFlags.Static | BindingFlags.NonPublic);
        if (displayText == null)
        {
            Console.Error.WriteLine("ScheduleComboTranslation.DisplayText was not found.");
            return 6;
        }

        string monday = displayText.Invoke(null, new object[] { "Monday" }) as string;
        string january = displayText.Invoke(null, new object[] { "January" }) as string;
        string day = displayText.Invoke(null, new object[] { "Day" }) as string;
        Console.WriteLine("SCHEDULE_MONDAY=" + monday);
        Console.WriteLine("SCHEDULE_JANUARY=" + january);
        Console.WriteLine("SCHEDULE_DAY=" + day);
        if (monday != "\u661f\u671f\u4e00" ||
            january != "\u4e00\u6708" ||
            day != "\u5929")
        {
            Console.Error.WriteLine("Schedule dropdown fallback translation is incorrect.");
            return 7;
        }

        Console.WriteLine("PASS: StartupHook loaded and translated a known resource");
        return 0;
    }
}

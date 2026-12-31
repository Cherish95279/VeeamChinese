using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Runtime.InteropServices;

// A .NET startup hook. Does not write to Veeam binaries, services or backup data.
public static class StartupHook
{
    private static Timer timer;
    private static readonly Dictionary<string,string> dictionary = new Dictionary<string,string>(StringComparer.Ordinal);
    private static readonly Dictionary<string,string> cache = new Dictionary<string,string>(StringComparer.Ordinal);
    private static readonly HashSet<string> translatedValues = new HashSet<string>(StringComparer.Ordinal);
    private static readonly List<Tuple<Regex,string,int[]>> patterns = new List<Tuple<Regex,string,int[]>>();
    private static readonly Regex relativeTimeRegex = new Regex(@"^(?<num>\d+)[ \t]+(?<unit>seconds?|secs?|minutes?|mins?|hours?|hrs?|days?|weeks?|months?|years?)(?<ago>[ \t]+ago)?$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    private static readonly HashSet<object> pendingForms = new HashSet<object>(ReferenceComparer.Instance);
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<object,object> formattedLists = new System.Runtime.CompilerServices.ConditionalWeakTable<object,object>();
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<object,object> formattedBindings = new System.Runtime.CompilerServices.ConditionalWeakTable<object,object>();
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<object,FormsTextWatcher> formsWatchers = new System.Runtime.CompilerServices.ConditionalWeakTable<object,FormsTextWatcher>();
    private static int wpfPending;
    private static string statusFile;
    private static long replacements;
    private static int ticking;
    private static long ticks;
    private static long formPasses;
    private delegate bool WindowCallback(IntPtr window,IntPtr data);
    [DllImport("user32.dll")] private static extern bool EnumWindows(WindowCallback callback,IntPtr data);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr parent,WindowCallback callback,IntPtr data);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern int GetClassName(IntPtr window,StringBuilder text,int count);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window,out uint pid);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr window);
    [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    private static extern IntPtr SendMessageTimeout(IntPtr window,uint message,UIntPtr wParam,StringBuilder lParam,uint flags,uint timeout,out UIntPtr result);
    [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    private static extern IntPtr SendMessageTimeout(IntPtr window,uint message,UIntPtr wParam,IntPtr lParam,uint flags,uint timeout,out UIntPtr result);
    private const uint WM_GETTEXT=0x000D,WM_SETTEXT=0x000C,SMTO_ABORTIFHUNG=0x0002;
    private sealed class ReferenceComparer:IEqualityComparer<object>
    {
        internal static readonly ReferenceComparer Instance=new ReferenceComparer();
        public new bool Equals(object x,object y){return object.ReferenceEquals(x,y);}
        public int GetHashCode(object value){return System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(value);}
    }

    public static void Initialize()
    {
        try
        {
            string process = System.Diagnostics.Process.GetCurrentProcess().ProcessName;
            bool fixture = process == "dotnet" && Environment.GetCommandLineArgs()[0].EndsWith("VeeamChineseFixture.dll",StringComparison.OrdinalIgnoreCase);
            if (!fixture && !new[]{"Veeam.Endpoint.Tray","Veeam.EndPoint.Backup","Veeam.Endpoint.RecoveryMedia","Veeam.EndPoint.FLR","Veeam.EndPoint.Recovery"}.Contains(process,StringComparer.OrdinalIgnoreCase)) return;
            if(string.Equals(Environment.GetEnvironmentVariable("VEEAM_CHINESE_LOG"),"1",StringComparison.Ordinal))
            {
                statusFile=Path.Combine(Path.GetTempPath(),"VeeamChinese","hook-status-"+System.Diagnostics.Process.GetCurrentProcess().Id+".txt");
            }
            using(Stream stream=typeof(StartupHook).Assembly.GetManifestResourceStream("Translations"))
            using(StreamReader reader=new StreamReader(stream,Encoding.UTF8))
            {
                string line;
                while((line=reader.ReadLine())!=null)
                {
                    string[] pair=line.Split('\t');
                    if(pair.Length!=2)continue;
                    string en=Encoding.UTF8.GetString(Convert.FromBase64String(pair[0]));
                    string zh=Encoding.UTF8.GetString(Convert.FromBase64String(pair[1]));
                    dictionary[Normalize(en)]=zh;
                    translatedValues.Add(zh);
                }
            }
            foreach(var pair in dictionary)
            {
                MatchCollection holes=Regex.Matches(pair.Key,@"\{(\d+)(?:[^{}]*)\}");
                if(holes.Count==0 || holes.Count>6 || pair.Key.Length<14)continue;
                string literal=Regex.Replace(pair.Key,@"\{[^{}]+\}","");
                if(literal.Count(char.IsLetter)<8)continue;
                string regex="^";int pos=0;var ids=new List<int>();
                foreach(Match hole in holes) {regex+=Regex.Escape(pair.Key.Substring(pos,hole.Index-pos))+"(.+?)";ids.Add(int.Parse(hole.Groups[1].Value));pos=hole.Index+hole.Length;}
                regex+=Regex.Escape(pair.Key.Substring(pos))+"$";
                patterns.Add(Tuple.Create(new Regex(regex,RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(15)),pair.Value,ids.ToArray()));
            }
            // UI language only. Do not change date/number parsing or stored data culture.
            System.Globalization.CultureInfo.DefaultThreadCurrentUICulture=System.Globalization.CultureInfo.GetCultureInfo("zh-CN");
            try{WpfTranslation.Initialize();}catch(Exception ex){Note("WpfLoadedRegistration",ex);}
            SafeWriteStatus("Loaded; dictionary="+dictionary.Count+"; version=13.1.2.812\r\n");
            timer=new Timer(Tick,null,50,250);
        }
        catch(Exception ex){ Note("Initialize",ex); }
    }

    private static string Normalize(string value)
    {
        return value.Replace("\r\n","\n").Replace("&","").Replace("_","").Trim();
    }
    private static string Translate(string text)
    {
        if(string.IsNullOrWhiteSpace(text) || text.Length>3000)return text;
        if(!Regex.IsMatch(text,"[A-Za-z]"))return text;
        string key=Normalize(text),value;
        lock(cache)
        {
            if(cache.TryGetValue(text,out value))return value;
            if(translatedValues.Contains(text))return text;
            if(dictionary.TryGetValue(key,out value))return Remember(text,value);
            string relTime=TryTranslateRelativeTime(key);
            if(relTime!=null)return Remember(text,relTime);
            if(key.IndexOf('\n')>=0)
            {
                string result=string.Join("\n",key.Split('\n').Select(line=>Translate(line)).ToArray());
                if(result!=key)return Remember(text,result);
            }
            // Preserve runtime values inside vendor's known display templates.
            foreach(var pattern in patterns)
            {
                try
                {
                    Match match=pattern.Item1.Match(key);if(!match.Success)continue;
                    string result=pattern.Item2;
                    for(int i=0;i<pattern.Item3.Length;i++)
                    {
                        int id=pattern.Item3[i]; string captured=match.Groups[i+1].Value;
                        result=Regex.Replace(result,@"\{"+id+@"(?:[^{}]*)\}",m=>captured);
                    }
                    if(!Regex.IsMatch(result,@"\{\d"))return Remember(text,result);
                }
                catch(RegexMatchTimeoutException) { }
            }
            if(cache.Count<24000)cache[text]=text;
        }
        return text;
    }
    private static string Remember(string source,string result)
    {
        if(cache.Count<24000){cache[source]=result;cache[result]=result;}
        return result;
    }
    private static string TryTranslateRelativeTime(string key)
    {
        Match m=relativeTimeRegex.Match(key);
        if(!m.Success)return null;
        string unit=m.Groups["unit"].Value.ToLowerInvariant();
        string zhUnit;
        if(unit.StartsWith("sec"))zhUnit="秒";
        else if(unit.StartsWith("min"))zhUnit="分钟";
        else if(unit.StartsWith("h"))zhUnit="小时";
        else if(unit.StartsWith("d"))zhUnit="天";
        else if(unit.StartsWith("w"))zhUnit="周";
        else if(unit.StartsWith("mo"))zhUnit="个月";
        else if(unit.StartsWith("y"))zhUnit="年";
        else return null;
        return m.Groups["num"].Value+" "+zhUnit+(m.Groups["ago"].Success?"前":"");
    }
    internal static string TranslateDisplay(string value){return Translate(value);}
    private static void SafeWriteStatus(string text)
    {
        if(statusFile==null)return;
        try
        {
            string dir=Path.GetDirectoryName(statusFile);
            if(!string.IsNullOrEmpty(dir))Directory.CreateDirectory(dir);
            File.WriteAllText(statusFile,text,Encoding.UTF8);
        }
        catch { }
    }
    private static void Note(string stage,Exception ex)
    {
        if(statusFile==null)return;
        try
        {
            string dir=Path.GetDirectoryName(statusFile);
            if(!string.IsNullOrEmpty(dir))Directory.CreateDirectory(dir);
            File.AppendAllText(statusFile,stage+": "+ex.GetType().Name+"\r\n",Encoding.UTF8);
        }
        catch { }
    }
    private static object Get(object obj,string name)
    {
        try {var p=Property(obj.GetType(),name); return p==null||p.GetIndexParameters().Length!=0?null:p.GetValue(obj,null);}catch{return null;}
    }
    private static PropertyInfo Property(Type type,string name)
    {
        for(Type t=type;t!=null;t=t.BaseType)
        {
            var property=t.GetProperty(name,BindingFlags.Instance|BindingFlags.Public|BindingFlags.DeclaredOnly);
            if(property!=null)return property;
        }
        return null;
    }
    private static bool IsA(Type type,string name)
    {
        for(Type t=type;t!=null;t=t.BaseType)if(t.FullName==name)return true;return false;
    }
    private static void TextProperty(object obj,string name,bool wpf)
    {
        try
        {
            PropertyInfo p=Property(obj.GetType(),name);
            if(p==null || !p.CanRead || !p.CanWrite || p.GetIndexParameters().Length!=0)return;
            object raw=p.GetValue(obj,null);string original=raw as string;if(original==null)return;
            if(wpf)
            {
                // SetCurrentValue preserves WPF bindings, unlike the CLR property setter.
                FieldInfo dp=null;
                for(Type t=obj.GetType();t!=null && dp==null;t=t.BaseType)dp=t.GetField(name+"Property",BindingFlags.Public|BindingFlags.Static|BindingFlags.DeclaredOnly);
                MethodInfo setter=obj.GetType().GetMethods().FirstOrDefault(m=>m.Name=="SetCurrentValue"&&m.GetParameters().Length==2);
                if(dp==null || setter==null)return;
                var dependencyObject=obj as System.Windows.DependencyObject;
                var dependencyProperty=dp.GetValue(null) as System.Windows.DependencyProperty;
                if(dependencyObject==null||dependencyProperty==null)return;
                // Translate at binding evaluation, rather than racing source updates every 450ms.
                if(WpfTranslation.Bind(dependencyObject,dependencyProperty))return;
                WpfTranslation.Watch(dependencyObject,dependencyProperty);
                string translated=Translate(original);if(translated==original)return;
                setter.Invoke(obj,new object[]{dependencyProperty,translated});
            }
            else {if(FormatFormsBinding(obj,name))return;string translated=Translate(original);if(translated==original)return;p.SetValue(obj,translated,null);}
            Interlocked.Increment(ref replacements);
        }
        catch { }
    }
    private static void WalkForms(object control,HashSet<object> seen)
    {
        if(control==null||!seen.Add(control))return;
        Type type=control.GetType();
        if(IsA(type,"System.Windows.Forms.ListControl"))FormatList(control);
        bool textInput=IsA(type,"System.Windows.Forms.TextBoxBase");
        bool editable=(textInput && !object.Equals(Get(control,"ReadOnly"),true))||IsA(type,"System.Windows.Forms.ComboBox")||IsA(type,"System.Windows.Forms.UpDownBase")||IsA(type,"System.Windows.Forms.ListControl")||type.Name.IndexOf("TextEdit",StringComparison.OrdinalIgnoreCase)>=0;
        foreach(string hint in new[]{"Prompting","PlaceholderText","ToolTipText"})TextProperty(control,hint,false);
        if(!editable)
        {
            if(IsA(type,"System.Windows.Forms.Control"))WatchForms(control);
            foreach(string p in new[]{"Text","Caption","Title","Description","HeaderText","ToolTipText","NextButtonText","FinishButtonText","NextText","BackText","CancelText","HelpText"})TextProperty(control,p,false);
        }
        foreach(string collection in new[]{"Controls","DropDownItems","Items","Columns","TabPages","WizardPages","PropertyPages"})
        {
            // Never translate rows containing user's filenames or backed-up data.
            if(collection=="Items" && (IsA(type,"System.Windows.Forms.ListView")||IsA(type,"System.Windows.Forms.ComboBox")||IsA(type,"System.Windows.Forms.ListBox")))continue;
            var children=Get(control,collection) as IEnumerable;
            if(children!=null) foreach(object child in children) WalkForms(child,seen);
        }
        object context=Get(control,"ContextMenuStrip");if(context!=null)WalkForms(context,seen);
        TranslateToolTips(control);
    }
    private static bool FormatFormsBinding(object control,string propertyName)
    {
        var list=Get(control,"DataBindings") as IEnumerable;if(list==null)return false;
        foreach(object binding in list)
        {
            if(!object.Equals(Get(binding,"PropertyName"),propertyName))continue;
            object marker;if(formattedBindings.TryGetValue(binding,out marker))return true;
            try
            {
                EventInfo evt=binding.GetType().GetEvent("Format");if(evt==null)return false;
                Delegate handler=Delegate.CreateDelegate(evt.EventHandlerType,typeof(StartupHook).GetMethod("ListFormat",BindingFlags.Static|BindingFlags.NonPublic));
                evt.AddEventHandler(binding,handler);
                formattedBindings.Add(binding,new object());
                Property(binding.GetType(),"FormattingEnabled").SetValue(binding,true,null);
                binding.GetType().GetMethod("ReadValue",Type.EmptyTypes).Invoke(binding,null);
                return true;
            }
            catch{return false;}
        }
        return false;
    }
    private static void WatchForms(object control)
    {
        FormsTextWatcher watcher;if(formsWatchers.TryGetValue(control,out watcher))return;
        try
        {
            watcher=new FormsTextWatcher(control);
            foreach(string eventName in new[]{"TextChanged","CaptionChanged","TitleChanged","DescriptionChanged"})
            {
                EventInfo evt=control.GetType().GetEvent(eventName);if(evt==null)continue;
                evt.AddEventHandler(control,Delegate.CreateDelegate(evt.EventHandlerType,watcher,typeof(FormsTextWatcher).GetMethod("Changed")));
            }
            EventInfo addedEvt=control.GetType().GetEvent("ControlAdded");
            if(addedEvt!=null)
            {
                addedEvt.AddEventHandler(control,Delegate.CreateDelegate(addedEvt.EventHandlerType,watcher,typeof(FormsTextWatcher).GetMethod("OnControlAdded")));
            }
            formsWatchers.Add(control,watcher);
        }
        catch { }
    }
    private sealed class FormsTextWatcher
    {
        readonly object control;bool updating;
        internal FormsTextWatcher(object control){this.control=control;}
        public void Changed(object sender,EventArgs args)
        {
            if(updating)return;updating=true;
            try{foreach(string p in new[]{"Text","Caption","Title","Description","HeaderText"})TextProperty(control,p,false);}
            finally{updating=false;}
        }
        public void OnControlAdded(object sender,EventArgs args)
        {
            if(updating)return;updating=true;
            try
            {
                object child=Get(args,"Control");
                if(child!=null)WalkForms(child,new HashSet<object>());
            }
            catch { }
            finally{updating=false;}
        }
    }
    private static void TranslateToolTips(object root)
    {
        for(Type type=root.GetType();type!=null&&type.Namespace!=null&&type.Namespace.StartsWith("Veeam");type=type.BaseType)
        {
            FieldInfo field=type.GetField("components",BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public|BindingFlags.DeclaredOnly);
            if(field==null)continue;
            object container=field.GetValue(root);var components=container==null?null:Get(container,"Components") as IEnumerable;
            if(components==null)continue;
            foreach(object component in components)
            {
                if(!IsA(component.GetType(),"System.Windows.Forms.ToolTip"))continue;
                TextProperty(component,"ToolTipTitle",false);
                MethodInfo get=component.GetType().GetMethods().FirstOrDefault(m=>m.Name=="GetToolTip"&&m.GetParameters().Length==1);
                MethodInfo set=component.GetType().GetMethods().FirstOrDefault(m=>m.Name=="SetToolTip"&&m.GetParameters().Length==2);
                if(get!=null&&set!=null)TranslateToolTipTree(root,component,get,set);
            }
        }
    }
    private static void TranslateToolTipTree(object control,object tooltip,MethodInfo get,MethodInfo set)
    {
        try
        {
            string original=get.Invoke(tooltip,new[]{control}) as string;
            if(original!=null){string translated=Translate(original);if(translated!=original)set.Invoke(tooltip,new object[]{control,translated});}
        }catch{}
        var children=Get(control,"Controls") as IEnumerable;
        if(children!=null)foreach(object child in children)TranslateToolTipTree(child,tooltip,get,set);
    }
    private static void FormatList(object list)
    {
        try { if(ScheduleComboTranslation.Apply(list))return; }
        catch { return; }
        object marker;if(formattedLists.TryGetValue(list,out marker))return;
        try
        {
            EventInfo evt=list.GetType().GetEvent("Format");
            if(evt==null)return;
            Delegate handler=Delegate.CreateDelegate(evt.EventHandlerType,typeof(StartupHook).GetMethod("ListFormat",BindingFlags.Static|BindingFlags.NonPublic));
            evt.AddEventHandler(list,handler);
            PropertyInfo enabled=Property(list.GetType(),"FormattingEnabled");if(enabled!=null)enabled.SetValue(list,true,null);
            formattedLists.Add(list,new object());
            MethodInfo refresh=list.GetType().GetMethod("Refresh",Type.EmptyTypes);if(refresh!=null)refresh.Invoke(list,null);
        }
        catch { }
    }
    private static void ListFormat(object sender,EventArgs args)
    {
        try
        {
            PropertyInfo p=Property(args.GetType(),"Value");object raw=p.GetValue(args,null);
            if(raw==null)return;
            // Real Veeam choices are model objects, not strings (e.g. CCompressionLevel).
            // Format only the rendered string; keep the original item and its numeric value intact.
            string original=raw as string??System.Convert.ToString(raw,System.Globalization.CultureInfo.CurrentCulture);
            if(original==null)return;string translated=Translate(original);
            if(translated!=original){p.SetValue(args,translated,null);Interlocked.Increment(ref replacements);}
        }
        catch { }
    }
    private static void WalkWpf(object obj,Type visualHelper,HashSet<object> seen)
    {
        if(obj==null||!seen.Add(obj))return;
        TranslateWpfElement(obj);
        // Runs, spans and hyperlinks are content elements; they are absent from the visual tree.
        var inlines=Get(obj,"Inlines") as IEnumerable;
        if(inlines!=null)foreach(object inline in inlines)WalkWpf(inline,visualHelper,seen);
        try
        {
            int count=(int)visualHelper.GetMethod("GetChildrenCount").Invoke(null,new[]{obj});
            MethodInfo get=visualHelper.GetMethod("GetChild");
            for(int i=0;i<count;i++)WalkWpf(get.Invoke(null,new object[]{obj,i}),visualHelper,seen);
        }
        catch { }
    }
    internal static void TranslateWpfElement(object obj)
    {
        if(obj==null)return;Type type=obj.GetType();
        bool editable=IsA(type,"System.Windows.Controls.Primitives.TextBoxBase")||IsA(type,"System.Windows.Controls.PasswordBox")||IsA(type,"System.Windows.Controls.ComboBox");
        if(!editable)
        {
            bool richText=IsA(type,"System.Windows.Controls.TextBlock")&&HasRichInlines(obj);
            foreach(string property in new[]{"Text","Content","Header","Title","ToolTip"})
                if(property!="Text"||!richText)TextProperty(obj,property,true);
        }
        var inlines=Get(obj,"Inlines") as IEnumerable;
        if(inlines!=null)foreach(object inline in inlines)TranslateWpfElement(inline);
    }
    private static bool HasRichInlines(object obj)
    {
        var children=Get(obj,"Inlines") as IEnumerable;if(children==null)return false;
        int count=0;foreach(object child in children){count++;if(!IsA(child.GetType(),"System.Windows.Documents.Run"))return true;}
        return count>1;
    }
    private static void Tick(object ignored)
    {
        if(Interlocked.CompareExchange(ref ticking,1,0)!=0)return;
        Interlocked.Increment(ref ticks);
        try
        {
            Assembly[] assemblies=AppDomain.CurrentDomain.GetAssemblies();
            Assembly forms=assemblies.FirstOrDefault(a=>a.GetName().Name=="System.Windows.Forms");
            if(forms!=null)
            {
                Type app=forms.GetType("System.Windows.Forms.Application");
                var open=app.GetProperty("OpenForms").GetValue(null,null) as IEnumerable;
                if(open!=null)foreach(object form in open)
                {
                    object current=form;
                    lock(pendingForms){if(!pendingForms.Add(current))continue;}
                    MethodInfo begin=current.GetType().GetMethod("BeginInvoke",new[]{typeof(Delegate)});
                    if(begin==null) { lock(pendingForms)pendingForms.Remove(current);continue; }
                    try {begin.Invoke(current,new object[]{new Action(()=> {try{WalkForms(current,new HashSet<object>());Interlocked.Increment(ref formPasses);}catch(Exception ex){Note("Forms",ex);}finally{lock(pendingForms)pendingForms.Remove(current);}})});}
                    catch {lock(pendingForms)pendingForms.Remove(current);}
                }
            }
            Assembly framework=assemblies.FirstOrDefault(a=>a.GetName().Name=="PresentationFramework");
            Assembly core=assemblies.FirstOrDefault(a=>a.GetName().Name=="PresentationCore");
            if(framework!=null && core!=null && Interlocked.CompareExchange(ref wpfPending,1,0)==0)
            {
                try
                {
                    object app=framework.GetType("System.Windows.Application").GetProperty("Current").GetValue(null,null);
                    object dispatcher=app==null?null:Get(app,"Dispatcher");
                    if(dispatcher==null)
                    {
                        Interlocked.Exchange(ref wpfPending,0);
                    }
                    else
                    {
                        Type visual=core.GetType("System.Windows.Media.VisualTreeHelper");
                        MethodInfo begin=dispatcher.GetType().GetMethod("BeginInvoke",new[]{typeof(Delegate),typeof(object[])});
                        begin.Invoke(dispatcher,new object[]{new Action(()=> {
                            try
                            {
                                var seen=new HashSet<object>();
                                foreach(object window in (IEnumerable)Get(app,"Windows"))WalkWpf(window,visual,seen);
                                Type sources=core.GetType("System.Windows.PresentationSource");
                                var list=sources.GetProperty("CurrentSources").GetValue(null,null) as IEnumerable;
                                if(list!=null)foreach(object source in list)WalkWpf(Get(source,"RootVisual"),visual,seen);
                            }
                            catch(Exception ex){Note("WPF",ex);}
                            finally{Interlocked.Exchange(ref wpfPending,0);}
                        }),new object[0]});
                    }
                }
                catch {Interlocked.Exchange(ref wpfPending,0);}
            }
            NativeDialogs();
        }
        catch { }
        finally {Interlocked.Exchange(ref ticking,0);}
    }
    private static void NativeDialogs()
    {
        uint own=(uint)System.Diagnostics.Process.GetCurrentProcess().Id;
        EnumWindows((window,data)=>{
            uint pid;GetWindowThreadProcessId(window,out pid);if(pid!=own)return true;
            var name=new StringBuilder(256);GetClassName(window,name,name.Capacity);
            if(name.ToString()!="#32770")return true;
            NativeText(window);
            EnumChildWindows(window,(child,state)=>{
                var cls=new StringBuilder(256);GetClassName(child,cls,cls.Capacity);
                if(cls.ToString()=="Static"||cls.ToString()=="Button")NativeText(child);
                return true;
            },IntPtr.Zero);
            return true;
        },IntPtr.Zero);
    }
    private static void NativeText(IntPtr window)
    {
        try
        {
            if(window==IntPtr.Zero||!IsWindow(window))return;
            uint pid;GetWindowThreadProcessId(window,out pid);
            if(pid!=(uint)System.Diagnostics.Process.GetCurrentProcess().Id)return;

            // GetWindowText/SetWindowText can synchronously message a window owned
            // by another UI thread in this process. Bound both operations so a
            // stalled dialog cannot hold the 250ms timer thread indefinitely.
            var text=new StringBuilder(4000);UIntPtr result;
            IntPtr read=SendMessageTimeout(window,WM_GETTEXT,new UIntPtr((uint)text.Capacity),text,
                SMTO_ABORTIFHUNG,100,out result);
            if(read==IntPtr.Zero)return;
            string original=text.ToString();string translated=Translate(original);
            if(translated==original)return;
            IntPtr native=Marshal.StringToHGlobalUni(translated);
            try
            {
                IntPtr written=SendMessageTimeout(window,WM_SETTEXT,UIntPtr.Zero,native,
                    SMTO_ABORTIFHUNG,100,out result);
                if(written!=IntPtr.Zero)Interlocked.Increment(ref replacements);
            }
            finally{Marshal.FreeHGlobal(native);}
        }
        catch(Exception ex){Note("NativeText",ex);}
    }
    public static long ReplacementCount {get{return Interlocked.Read(ref replacements);}}
    public static string Diagnostics {get{return "ticks="+Interlocked.Read(ref ticks)+" forms="+Interlocked.Read(ref formPasses)+" replacements="+ReplacementCount+" ticking="+ticking;}}
}

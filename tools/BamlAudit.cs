using System;
using System.IO;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Resources;
using System.Xaml;
using System.Windows;
class BamlAudit
{
 [STAThread] static int Main(string[] args)
 {
  string dir=args[0];
  AppDomain.CurrentDomain.AssemblyResolve+=(s,e)=>{string path=Path.Combine(dir,new AssemblyName(e.Name).Name+".dll");return File.Exists(path)?Assembly.LoadFrom(path):null;};
  Type readerType=typeof(FrameworkElement).Assembly.GetType("System.Windows.Baml2006.Baml2006Reader");
  Type settingsType=typeof(FrameworkElement).Assembly.GetType("System.Windows.Baml2006.Baml2006ReaderSettings");
  if(args.Length<2){Console.WriteLine(readerType);foreach(var c in readerType.GetConstructors(BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic))Console.WriteLine(c);foreach(var p in settingsType.GetProperties(BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic))Console.WriteLine(p);return 0;}
  var strings=new HashSet<string>();int files=0,failed=0;
  foreach(string file in Directory.GetFiles(dir,"Veeam*.dll"))
  {
   try{
    Assembly asm=Assembly.LoadFrom(file);
    foreach(string resource in asm.GetManifestResourceNames().Where(n=>n.EndsWith(".g.resources")))
    using(var res=new ResourceReader(asm.GetManifestResourceStream(resource)))
    foreach(DictionaryEntry entry in res)
    {
     if(!((string)entry.Key).EndsWith(".baml"))continue;
     try{
      var stream=entry.Value as Stream;if(stream==null)continue;
      object settings=Activator.CreateInstance(settingsType,true);
      var local=settingsType.GetProperty("LocalAssembly",BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic);
      if(local!=null)local.SetValue(settings,asm,null);
      using(var reader=(XamlReader)Activator.CreateInstance(readerType,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic,null,new object[]{stream,settings},null))
       while(reader.Read())if(reader.NodeType==XamlNodeType.Value&&reader.Value is string)strings.Add((string)reader.Value);
      files++;
     }catch(Exception ex){failed++;Console.WriteLine("BAML_ERROR "+Path.GetFileName(file)+" "+entry.Key+" "+ex.GetType().Name);}
    }
   }catch{}
  }
  File.WriteAllLines(args[1],strings.Select(s=>Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(s))),System.Text.Encoding.UTF8);
  Console.WriteLine("BAML parsed="+files+" failed="+failed+" strings="+strings.Count);return failed==0?0:1;
 }
}

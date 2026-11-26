using System;using System.IO;using System.Linq;using System.Reflection;using System.Collections;using System.Collections.Generic;using System.Text;using System.Text.RegularExpressions;using System.Windows.Forms;
class RuntimeAudit
{
 sealed class NoActivateForm:Form{protected override bool ShowWithoutActivation{get{return true;}}}
 static readonly List<string> missing=new List<string>();static readonly List<string> errors=new List<string>();static int strings,options,controls;
 static MethodInfo walk,translate;
 static bool Human(string value){return !string.IsNullOrWhiteSpace(value)&&Regex.IsMatch(value,"[A-Za-z]")&&!Regex.IsMatch(value,@"^(?:[<>\d\s:./%+\-]*|\d*\s*(?:KB|MB|GB|TB|PB)|Mbps|KB/s|MB/s|SQL|WAN|NAS|USB|SMB|SMTP|NTFS|ReFS|Veeam|Microsoft|Oracle|Windows|FirstName|LastName)$",RegexOptions.IgnoreCase)&&!Regex.IsMatch(value,@"^(?:label|button|comboBox|groupBox|checkBox|radioButton|textBox|tabPage|userControl)\d+$",RegexOptions.IgnoreCase);}
 static void Text(string context,string value){if(string.IsNullOrWhiteSpace(value))return;strings++;if(Human(value)&&!Regex.IsMatch(value,@"[\u3400-\u9fff]"))missing.Add(context+"\t"+value);}
 static object Get(object obj,string name){for(Type t=obj.GetType();t!=null;t=t.BaseType){var p=t.GetProperty(name,BindingFlags.Instance|BindingFlags.Public|BindingFlags.DeclaredOnly);if(p!=null){try{return p.GetValue(obj,null);}catch{return null;}}}return null;}
 static void Inspect(object root,string context,HashSet<object> seen)
 {
  if(root==null||!seen.Add(root))return;var c=root as Control;
  var input=c as TextBoxBase;if(input!=null&&!input.ReadOnly||c is UpDownBase)return;
  var combo=root as ListControl;
  if(combo!=null){var items=Get(root,"Items") as IEnumerable;if(items!=null)foreach(object item in items){options++;Text(context+"/option",combo.GetItemText(item));}}
  else foreach(string property in new[]{"Text","Title","Description","HeaderText","ToolTipText","Prompting"}){string value=Get(root,property) as string;if(value!=null)Text(context+"/"+root.GetType().Name+"/"+property,value);}
  foreach(string property in new[]{"Controls","Columns","DropDownItems","WizardPages","PropertyPages"}){var list=Get(root,property) as IEnumerable;if(list!=null)foreach(object child in list)Inspect(child,context,seen);}
 }
 static void Apply(Control control){walk.Invoke(null,new object[]{control,new HashSet<object>()});}
 static void ModelControl(Assembly core,Assembly ui,string typeName,string modelName,string factory,object[] factoryArgs,string fillName,string descField,string description)
 {
  var type=ui.GetType("Veeam.EndPoint.Backup.UI."+typeName,true);using(var control=(Control)Activator.CreateInstance(type))
  {
   Type model=core.GetType("Veeam.EndPoint.Backup."+modelName,true);
   var values=(Array)model.GetMethod(factory,BindingFlags.Public|BindingFlags.Static).Invoke(null,factoryArgs);
   string[] before=values.Cast<object>().Select(v=>v.ToString()+"|"+Get(v,"Value")+"|"+Get(v,description)).ToArray();
   type.GetMethod(fillName,BindingFlags.Instance|BindingFlags.NonPublic).Invoke(control,new object[]{values});
   Apply(control);
   ComboBox combo=Descendants(control).OfType<ComboBox>().Single();
   for(int i=0;i<combo.Items.Count;i++)
   {
   combo.SelectedIndex=i;
    string title=combo.GetItemText(combo.Items[i]);string detail=(string)Get(type.GetField(descField,BindingFlags.NonPublic|BindingFlags.Instance).GetValue(control),"Text");
    Console.WriteLine(typeName+" ["+i+"] "+title+" | "+detail);
    options++;Text(typeName+"/dynamic-option",title);Text(typeName+"/dynamic-description",detail);
    if(!ReferenceEquals(combo.SelectedItem,values.GetValue(i)))errors.Add(typeName+" item identity changed");
   }
   string[] after=values.Cast<object>().Select(v=>v.ToString()+"|"+Get(v,"Value")+"|"+Get(v,description)).ToArray();
   if(!before.SequenceEqual(after))errors.Add(typeName+" model changed");
   controls++;
  }
 }
 static IEnumerable<Control> Descendants(Control c){foreach(Control child in c.Controls){yield return child;foreach(Control next in Descendants(child))yield return next;}}
 [STAThread]static int Main(string[] args)
 {
  Application.EnableVisualStyles();string dir=@"C:\Program Files\Veeam\Endpoint Backup";
  AppDomain.CurrentDomain.AssemblyResolve+=(s,e)=>{string file=Path.Combine(dir,new AssemblyName(e.Name).Name+".dll");return File.Exists(file)?Assembly.LoadFrom(file):null;};
  var ui=Assembly.LoadFrom(Path.Combine(dir,"Veeam.EndPoint.Backup.dll"));var core=Assembly.LoadFrom(Path.Combine(dir,"Veeam.EndPoint.Core.dll"));
  var hook=AppDomain.CurrentDomain.GetAssemblies().Single(a=>a.GetName().Name=="ChineseHook").GetType("StartupHook");walk=hook.GetMethod("WalkForms",BindingFlags.NonPublic|BindingFlags.Static);translate=hook.GetMethod("Translate",BindingFlags.NonPublic|BindingFlags.Static);
  foreach(string line in File.ReadAllLines(args[0],Encoding.UTF8))
  {
   string name=line.Split('|')[0].Trim();if(name.EndsWith("OracleBackupOptionsCtrl")||name.EndsWith("VbrRepositoryCtrl"))continue;
   try{using(var control=(Control)Activator.CreateInstance(ui.GetType(name,true))){var checks=Descendants(control).OfType<CheckBox>().ToDictionary(x=>x,x=>x.Checked);Apply(control);Inspect(control,name,new HashSet<object>());InspectTips(control,name);foreach(var check in checks)if(check.Key.Checked!=check.Value)errors.Add(name+" checkbox value changed");controls++;}}
   catch(Exception ex){errors.Add(name+" "+(ex.InnerException??ex).GetType().Name);}
  }
  for(int i=0;i<2;i++)ModelControl(core,ui,"CompressionLevelCtrl","CCompressionLevel","GetAvailableCompressionLevels",new object[]{i==1},"FillCompressionLevels","_lblCompressSolution","Solution");
  for(int i=0;i<2;i++)for(int j=0;j<2;j++)ModelControl(core,ui,"StgBlockSizeCtrl","CStgBlockSizeLevel","GetAvailableStgBlockSizes",new object[]{i==1,j==1},"FillStgBlockSizeLevels","_lblStgBlockSizeDescription","Description");
  if(args.Length>3)RenderStorage(core,ui,args[3]);
  File.WriteAllLines(args[1],missing.Distinct(),Encoding.UTF8);File.WriteAllLines(args[2],errors,Encoding.UTF8);
  Console.WriteLine("CONTROL_SCENARIOS="+controls+" DISPLAY_STRINGS="+strings+" OPTIONS="+options+" MISSING="+missing.Distinct().Count()+" ERRORS="+errors.Count);
  foreach(string error in errors)Console.WriteLine("ERROR "+error);
  return missing.Count==0&&errors.Count==0?0:1;
 }
 static void RenderStorage(Assembly core,Assembly ui,string path)
 {
  using(var form=new NoActivateForm{Text="高级设置 · 存储",ClientSize=new System.Drawing.Size(710,760),Font=new System.Drawing.Font("Microsoft YaHei UI",10),ShowInTaskbar=false,Opacity=0})
  using(var storage=(Control)Activator.CreateInstance(ui.GetType("Veeam.EndPoint.Backup.UI.StorageCtrl",true)))
  {
   form.Padding=new Padding(18);form.Controls.Add(storage);storage.Dock=DockStyle.Fill;
   object compression=storage.GetType().GetField("_ctrlCompressionLevel",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(storage);
   compression.GetType().GetMethod("Init").Invoke(compression,new object[]{false,5});
   object block=storage.GetType().GetField("_ctrlStgBlockSize",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(storage);
   var sizes=(Array)core.GetType("Veeam.EndPoint.Backup.CStgBlockSizeLevel").GetMethod("GetAvailableStgBlockSizes").Invoke(null,new object[]{false,false});
   object choice=sizes.Cast<object>().First(x=>x.ToString()=="1MB (recommended)");
   block.GetType().GetMethod("Init").Invoke(block,new object[]{false,Get(choice,"Value")});
   form.Show();Application.DoEvents();form.PerformLayout();storage.PerformLayout();Apply(storage);form.PerformLayout();Application.DoEvents();
   using(var bitmap=new System.Drawing.Bitmap(form.Width,form.Height)){form.DrawToBitmap(bitmap,new System.Drawing.Rectangle(0,0,form.Width,form.Height));bitmap.Save(path,System.Drawing.Imaging.ImageFormat.Png);}
  }
 }
 static void InspectTips(Control root,string context)
 {
  foreach(Control owner in new[]{root}.Concat(Descendants(root)))
  for(Type t=owner.GetType();t!=null&&t.Namespace!=null&&t.Namespace.StartsWith("Veeam");t=t.BaseType)
  {
   var field=t.GetField("components",BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public|BindingFlags.DeclaredOnly);if(field==null)continue;
   var container=field.GetValue(owner) as System.ComponentModel.IContainer;if(container==null)continue;
   foreach(ToolTip tip in container.Components.OfType<ToolTip>())
   {
    Text(context+"/tooltip-title",tip.ToolTipTitle);
    foreach(Control child in new[]{owner}.Concat(Descendants(owner)))Text(context+"/tooltip",tip.GetToolTip(child));
   }
  }
 }
}

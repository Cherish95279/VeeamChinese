using System;
using System.IO;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using System.Reflection;
using System.Collections.Generic;
using F=System.Windows.Forms;
public class Model:INotifyPropertyChanged {
 string value="Last backup:";
 public string Value {get{return value;}set{this.value=value;if(PropertyChanged!=null)PropertyChanged(this,new PropertyChangedEventArgs("Value"));}}
 public event PropertyChangedEventHandler PropertyChanged;
}
public class FixtureMultiConverter:IMultiValueConverter {
 public object Convert(object[] values,Type targetType,object parameter,System.Globalization.CultureInfo culture) {
  return values!=null&&values.Length>0?values[0]:DependencyProperty.UnsetValue;
 }
 public object[] ConvertBack(object value,Type[] targetTypes,object parameter,System.Globalization.CultureInfo culture) {
  var result=new object[targetTypes.Length];for(int i=0;i<result.Length;i++)result[i]=Binding.DoNothing;return result;
 }
}
class Fixture {
 [STAThread] static int Main() {
  try {
   var form=new F.Form {Text="New Backup Job",Opacity=0,ShowInTaskbar=false};
   var label=new F.Label{Text="Type in a name and description for this backup job.",Width=600};
   var button=new F.Button{Text="Next >",Top=50};
   var input=new F.TextBox{Text="Name",Top=100};
   var combo=new F.ComboBox{Top=140,DropDownStyle=F.ComboBoxStyle.DropDownList};combo.Items.Add("Monday");combo.SelectedIndex=0;
   form.Controls.Add(label);form.Controls.Add(button);form.Controls.Add(input);form.Controls.Add(combo);
   var timer=new F.Timer{Interval=1800};timer.Tick+=(s,e)=>{
    timer.Stop();
    Console.WriteLine("FORMS_TITLE="+form.Text);Console.WriteLine("FORMS_LABEL="+label.Text);Console.WriteLine("FORMS_BUTTON="+button.Text);Console.WriteLine("FORMS_INPUT="+input.Text);
    Console.WriteLine("COMBO_DISPLAY="+combo.GetItemText(combo.Items[0])+" COMBO_VALUE="+combo.Items[0]);
    if(form.Text!="新建备份任务"||button.Text!="下一步 >"||input.Text!="Name"||combo.GetItemText(combo.Items[0])!="星期一"||(string)combo.Items[0]!="Monday")throw new Exception("WinForms check failed");form.Close();
   };timer.Start();F.Application.Run(form);
   string vendorRoot=@"C:\Program Files\Veeam\Endpoint Backup";
   AppDomain.CurrentDomain.AssemblyResolve+=(s,e)=>{string path=Path.Combine(vendorRoot,new AssemblyName(e.Name).Name+".dll");return File.Exists(path)?Assembly.LoadFrom(path):null;};
   var backup=Assembly.LoadFrom(Path.Combine(vendorRoot,"Veeam.EndPoint.Backup.dll"));
   var mode=(F.Control)Activator.CreateInstance(backup.GetType("Veeam.EndPoint.Backup.UI.BackupModeCtrl",true));
   var vendorForm=new F.Form{Text="Vendor control fixture",Opacity=0,ShowInTaskbar=false};vendorForm.Controls.Add(mode);
   var vt=new F.Timer{Interval=4500};vt.Tick+=(s,e)=>{
    vt.Stop();var labels=new List<string>();Collect(mode,labels);Console.WriteLine("VENDOR_MODE="+string.Join(" | ",labels));
    Console.WriteLine("PLUGIN_DIAGNOSTICS="+typeof(StartupHook).GetProperty("Diagnostics").GetValue(null,null));
    if(!labels.Exists(x=>x.Contains("整台计算机")))Console.WriteLine("VENDOR_FAIL");vendorForm.Close();
   };vt.Start();F.Application.Run(vendorForm);
   foreach(string vendorType in new[]{"BackupCtrl","DestinationTypeCtrl","DesktopPeriodicallyScheduleCtrl","StorageCtrl"})
   {
    var c=(F.Control)Activator.CreateInstance(backup.GetType("Veeam.EndPoint.Backup.UI."+vendorType,true));
    var f=new F.Form{Opacity=0,ShowInTaskbar=false};f.Controls.Add(c);
    var verify=new F.Timer{Interval=1300};verify.Tick+=(s,e)=>{verify.Stop();var values=new List<string>();Collect(c,values);Console.WriteLine("VENDOR_"+vendorType+"="+string.Join(" | ",values));f.Close();};verify.Start();F.Application.Run(f);
   }
   var app=new Application();var window=new Window{Title="Veeam translation fixture",Opacity=0,ShowInTaskbar=false,Width=600,Height=250};
   var panel=new StackPanel();var text=new TextBlock();var model=new Model();
   text.SetBinding(TextBlock.TextProperty,new Binding("Value"){Source=model});
   var multiText=new TextBlock();var multi=new MultiBinding{Converter=new FixtureMultiConverter(),Mode=BindingMode.OneWay};
   multi.Bindings.Add(new Binding("Value"){Source=model,Mode=BindingMode.OneWay});
   multi.Bindings.Add(new Binding("Value"){Source=model,Mode=BindingMode.OneWay});
   multiText.SetBinding(TextBlock.TextProperty,multi);
   var twoWayText=new TextBlock();twoWayText.SetBinding(TextBlock.TextProperty,new Binding("Value"){Source=model,Mode=BindingMode.TwoWay});
   var priorityText=new TextBlock();var priority=new PriorityBinding();
   priority.Bindings.Add(new Binding("Value"){Source=model,Mode=BindingMode.OneWay});
   priority.Bindings.Add(new Binding("Value"){Source=model,Mode=BindingMode.OneWay});
   priorityText.SetBinding(TextBlock.TextProperty,priority);
   var wpfInput=new TextBox{Text="Name"};panel.Children.Add(text);panel.Children.Add(multiText);panel.Children.Add(twoWayText);panel.Children.Add(priorityText);panel.Children.Add(wpfInput);window.Content=panel;
   int stage=0;var wt=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(1600)};
   wt.Tick+=(s,e)=>{
    if(stage++==0){Console.WriteLine("WPF_INITIAL="+text.Text);Console.WriteLine("WPF_BINDING="+BindingOperations.IsDataBound(text,TextBlock.TextProperty));var clonedMulti=BindingOperations.GetMultiBinding(multiText,TextBlock.TextProperty);
    var clonedPriority=BindingOperations.GetPriorityBinding(priorityText,TextBlock.TextProperty);
    if(text.Text!="上次备份："||multiText.Text!="上次备份："||twoWayText.Text!="Last backup:"||priorityText.Text!="上次备份："||!BindingOperations.IsDataBound(text,TextBlock.TextProperty)||clonedMulti==null||clonedPriority==null||object.ReferenceEquals(clonedMulti.Bindings[0],multi.Bindings[0])||object.ReferenceEquals(clonedPriority.Bindings[0],priority.Bindings[0]))throw new Exception("WPF initial or binding-clone failed");model.Value="Summary";}
    else{Console.WriteLine("WPF_UPDATED="+text.Text);Console.WriteLine("WPF_MULTI_UPDATED="+multiText.Text);Console.WriteLine("WPF_PRIORITY_UPDATED="+priorityText.Text);Console.WriteLine("WPF_TWOWAY_UNCHANGED="+twoWayText.Text);Console.WriteLine("WPF_INPUT="+wpfInput.Text);if(text.Text!="摘要"||multiText.Text!="摘要"||priorityText.Text!="摘要"||twoWayText.Text!="Summary"||model.Value!="Summary"||wpfInput.Text!="Name")throw new Exception("WPF update or TwoWay safety failed");wt.Stop();window.Close();}
   };wt.Start();app.Run(window);Console.WriteLine("PASS");return 0;
  }catch(Exception ex){Console.WriteLine(ex);return 1;}
 }
 static void Collect(F.Control c,List<string> list){if(!string.IsNullOrWhiteSpace(c.Text))list.Add(c.Text);foreach(F.Control child in c.Controls)Collect(child,list);}
}

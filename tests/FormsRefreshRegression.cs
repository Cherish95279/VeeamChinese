using System;using System.ComponentModel;using System.Windows.Forms;
class RefreshModel:INotifyPropertyChanged{string text="Settings";public string Text{get{return text;}set{text=value;if(PropertyChanged!=null)PropertyChanged(this,new PropertyChangedEventArgs("Text"));}}public event PropertyChangedEventHandler PropertyChanged;}
class RealChoice{public int Value=5;public string Name="Optimal (recommended)";public override string ToString(){return Name;}}
class QuietForm:Form{protected override bool ShowWithoutActivation{get{return true;}}}
class FormsRegression
{
 [STAThread]static int Main()
 {
  Application.EnableVisualStyles();var form=new QuietForm{Opacity=0,ShowInTaskbar=false};var model=new RefreshModel();
  var bound=new Label{Top=10,Width=300};bound.DataBindings.Add(new Binding("Text",model,"Text",true,DataSourceUpdateMode.OnPropertyChanged));
  var direct=new Label{Text="Settings",Top=40,Width=300};
  var input=new TextBox{Top=70};input.DataBindings.Add(new Binding("Text",model,"Text",true,DataSourceUpdateMode.OnPropertyChanged));
  var disabled=new Label{Text="Configure and test",Enabled=false,Top=100,Width=300};
  var choice=new RealChoice();var combo=new ComboBox{Top=130,DropDownStyle=ComboBoxStyle.DropDownList,Width=300};combo.Items.Add(choice);combo.SelectedIndex=0;
  form.Controls.AddRange(new Control[]{bound,direct,input,disabled,combo});
  int updates=0,english=0,badSource=0,badInput=0;var timer=new Timer{Interval=20};var startup=new Timer{Interval=700};
  startup.Tick+=(s,e)=>{startup.Stop();timer.Start();};startup.Start();
  timer.Tick+=(s,e)=>{
   string source=updates%2==0?"Settings":"Summary";string chinese=source=="Settings"?"设置":"摘要";
   model.Text=source;direct.Text=source;updates++;
   if(bound.Text!=chinese||direct.Text!=chinese)english++;
   if(model.Text!=source)badSource++;
   if(input.Text!=source)badInput++;
   if(updates==60){timer.Stop();Console.WriteLine("FORMS_ENGLISH_UPDATES="+english);Console.WriteLine("SOURCE_CHANGES="+badSource);Console.WriteLine("INPUT_CHANGES="+badInput);Console.WriteLine("DISABLED_LABEL="+disabled.Text);Console.WriteLine("MODEL_OPTION="+combo.GetItemText(choice));Console.WriteLine("ORIGINAL_OPTION="+choice.Name+" VALUE="+choice.Value);
    bool pass=english==0&&badSource==0&&badInput==0&&disabled.Text=="配置并测试"&&combo.GetItemText(choice)=="最优（推荐）"&&choice.Name=="Optimal (recommended)"&&choice.Value==5;Console.WriteLine(pass?"PASS":"FAIL");Environment.ExitCode=pass?0:1;form.Close();}
  };
  Application.Run(form);return Environment.ExitCode;
 }
}

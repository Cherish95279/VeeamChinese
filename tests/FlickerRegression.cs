using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Threading;

class ChangingModel:INotifyPropertyChanged
{
    string text="Settings";
    public string Text{get{return text;}set{text=value;if(PropertyChanged!=null)PropertyChanged(this,new PropertyChangedEventArgs("Text"));}}
    public event PropertyChangedEventHandler PropertyChanged;
}
class SpyConverter:IValueConverter
{
    public int Calls;
    public object Convert(object value,Type t,object parameter,CultureInfo culture){Calls++;return value;}
    public object ConvertBack(object value,Type t,object parameter,CultureInfo culture){return value;}
}
class Regression
{
    [STAThread] static int Main()
    {
        var app=new Application();var window=new Window{Opacity=0,ShowInTaskbar=false,Width=600,Height=300,Title="Translation regression"};
        var panel=new StackPanel();window.Content=panel;
        var model=new ChangingModel();var originalConverter=new SpyConverter();
        var checkbox=new CheckBox();checkbox.SetBinding(ContentControl.ContentProperty,new Binding("Text"){Source=model,Mode=BindingMode.OneWay,Converter=originalConverter});panel.Children.Add(checkbox);
        var text=new TextBlock();text.SetBinding(TextBlock.TextProperty,new Binding("Text"){Source=model,Mode=BindingMode.OneWay});panel.Children.Add(text);
        var formatted=new TextBlock();formatted.SetBinding(TextBlock.TextProperty,new Binding("Text"){Source=model,StringFormat="Last backup: {0}"});panel.Children.Add(formatted);
        var direct=new TextBlock{Text="Settings"};panel.Children.Add(direct);
        var first=new Run("Manage networks");var hyperlink=new Hyperlink(first);var linkText=new TextBlock();linkText.Inlines.Add(hyperlink);panel.Children.Add(linkText);
        var second=new Run("Manage registered storage devices");var secondLink=new Hyperlink(new Span(second));var secondText=new TextBlock();secondText.Inlines.Add(secondLink);panel.Children.Add(secondText);
        var third=new Run("Configure and test");var disabledLink=new Hyperlink(third){IsEnabled=false};var thirdText=new TextBlock();thirdText.Inlines.Add(disabledLink);panel.Children.Add(thirdText);
        var input=new TextBox{Text="Settings"};panel.Children.Add(input);
        int updates=0,englishFrames=0,directEnglishFrames=0,clicks=0;
        hyperlink.Click+=(s,e)=>clicks++;
        var timer=new DispatcherTimer(DispatcherPriority.Normal){Interval=TimeSpan.FromMilliseconds(20)};
        var startup=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(700)};
        startup.Tick+=(s,e)=>{startup.Stop();timer.Start();};startup.Start();
        timer.Tick+=(s,e)=>{
            string source=(updates%2==0)?"Settings":"Summary";
            model.Text=source;direct.Text=source;updates++;
            // Source changes repeatedly, faster than the original 450ms polling interval.
            window.Dispatcher.BeginInvoke(DispatcherPriority.Render,new Action(()=>{
                string current=text.Text;
                if(current=="Settings"||current=="Summary"||object.Equals(checkbox.Content,"Settings")||object.Equals(checkbox.Content,"Summary"))englishFrames++;
                if(direct.Text=="Settings"||direct.Text=="Summary")directEnglishFrames++;
            }));
            if(updates>=60){timer.Stop();window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>{
                hyperlink.RaiseEvent(new RoutedEventArgs(Hyperlink.ClickEvent));
                Console.WriteLine("BINDING_ENGLISH_FRAMES="+englishFrames);
                Console.WriteLine("DIRECT_ENGLISH_FRAMES="+directEnglishFrames);
                Console.WriteLine("LINK_NETWORKS="+first.Text);
                Console.WriteLine("LINK_STORAGE="+second.Text);
                Console.WriteLine("LINK_CONFIGURE="+third.Text);
                Console.WriteLine("LINKS_PRESERVED="+(hyperlink.Parent==linkText&&secondLink.Parent==secondText&&clicks==1));
                Console.WriteLine("SOURCE_UNCHANGED="+(model.Text=="Summary"));
                Console.WriteLine("INPUT_UNCHANGED="+(input.Text=="Settings"));
                Console.WriteLine("ORIGINAL_CONVERTER_CALLS="+originalConverter.Calls);
                Console.WriteLine("FORMATTED="+formatted.Text);
                bool pass=englishFrames==0&&directEnglishFrames==0&&first.Text=="管理网络"&&second.Text=="管理已注册的存储设备"&&third.Text=="配置并测试"&&hyperlink.Parent==linkText&&secondLink.Parent==secondText&&clicks==1&&input.Text=="Settings"&&model.Text=="Summary"&&originalConverter.Calls>10&&formatted.Text=="上次备份：摘要";
                Console.WriteLine(pass?"PASS":"FAIL");Environment.ExitCode=pass?0:1;window.Close();
            }));}
        };
        app.Run(window);return Environment.ExitCode;
    }
}

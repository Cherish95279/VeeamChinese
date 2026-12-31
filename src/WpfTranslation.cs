using System;
using System.Windows;
using System.Windows.Data;
using System.Globalization;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;

internal static class WpfTranslation
{
    static readonly ConditionalWeakTable<DependencyObject,Dictionary<DependencyProperty,Watcher>> watchers=new ConditionalWeakTable<DependencyObject,Dictionary<DependencyProperty,Watcher>>();
    internal static void Initialize()
    {
        // Translate new controls before their first rendered frame, including settings pages.
        EventManager.RegisterClassHandler(typeof(FrameworkElement),FrameworkElement.LoadedEvent,new RoutedEventHandler(Loaded),true);
        EventManager.RegisterClassHandler(typeof(FrameworkContentElement),FrameworkContentElement.LoadedEvent,new RoutedEventHandler(Loaded),true);
        EventManager.RegisterClassHandler(typeof(FrameworkElement),FrameworkElement.UnloadedEvent,new RoutedEventHandler(Unloaded),true);
        EventManager.RegisterClassHandler(typeof(FrameworkContentElement),FrameworkContentElement.UnloadedEvent,new RoutedEventHandler(Unloaded),true);
    }
    static void Loaded(object sender,RoutedEventArgs args)
    {
        StartupHook.TranslateWpfElement(sender);
    }
    static void Unloaded(object sender,RoutedEventArgs args)
    {
        var target=sender as DependencyObject;if(target==null)return;
        Dictionary<DependencyProperty,Watcher> list;
        if(watchers.TryGetValue(target,out list))
        {
            foreach(var item in list.Values)item.Dispose();
            watchers.Remove(target);
        }
    }
    internal static void Watch(DependencyObject target,DependencyProperty property)
    {
        var element=target as FrameworkElement;var content=target as FrameworkContentElement;
        if(element!=null&&!element.IsLoaded || content!=null&&!content.IsLoaded)return;
        var list=watchers.GetOrCreateValue(target);
        if(!list.ContainsKey(property))list[property]=new Watcher(target,property);
    }
    sealed class Watcher:IDisposable
    {
        readonly DependencyObject target;
        readonly DependencyProperty property;
        readonly DependencyPropertyDescriptor descriptor;
        readonly EventHandler handler;
        bool updating;
        internal Watcher(DependencyObject target,DependencyProperty property)
        {
            this.target=target;this.property=property;
            descriptor=DependencyPropertyDescriptor.FromProperty(property,target.GetType());
            handler=Changed;if(descriptor!=null)descriptor.AddValueChanged(target,handler);
        }
        void Changed(object sender,EventArgs args)
        {
            if(updating)return;updating=true;
            try
            {
                if(Bind(target,property))return;
                string original=target.GetValue(property) as string;if(original==null)return;
                string translated=StartupHook.TranslateDisplay(original);
                if(translated!=original)target.SetCurrentValue(property,translated);
            }
            catch { }
            finally{updating=false;}
        }
        public void Dispose(){if(descriptor!=null)descriptor.RemoveValueChanged(target,handler);}
    }
    internal static bool Bind(DependencyObject target,DependencyProperty property)
    {
        BindingBase original=BindingOperations.GetBindingBase(target,property);
        if(original==null)return false;
        Binding simple=original as Binding;
        if(simple!=null&&simple.Converter is TextConverter)return true;
        MultiBinding multi=original as MultiBinding;
        if(multi!=null&&multi.Converter is MultiTextConverter)return true;
        PriorityBinding priority=original as PriorityBinding;
        if(priority!=null&&Localized(priority))return true;

        // A translated target value must never flow back into a Veeam model.
        // Editable/two-way bindings are left completely untouched.
        if(!CanTranslate(original,target,property))return true;
        BindingBase localized=Clone(original);
        // Unknown BindingBase implementations are safer left untouched than
        // replaced with a partial clone or overwritten through SetCurrentValue.
        if(localized==null)return true;
        BindingOperations.SetBinding(target,property,localized);
        return true;
    }
    static object Text(object value)
    {
        string s=value as string;return s==null?value:StartupHook.TranslateDisplay(s);
    }
    static void Base(BindingBase from,BindingBase to)
    {
        to.BindingGroupName=from.BindingGroupName;
        to.Delay=from.Delay;
        to.FallbackValue=Text(from.FallbackValue);
        to.TargetNullValue=Text(from.TargetNullValue);
        to.StringFormat=from.StringFormat==null?null:StartupHook.TranslateDisplay(from.StringFormat);
    }
    static bool CanTranslate(BindingBase binding,DependencyObject target,DependencyProperty property)
    {
        BindingMode mode=BindingMode.Default;
        Binding simple=binding as Binding;
        MultiBinding multi=binding as MultiBinding;
        PriorityBinding priority=binding as PriorityBinding;
        if(simple!=null)mode=simple.Mode;
        else if(multi!=null)
        {
            mode=multi.Mode;
            foreach(var child in multi.Bindings)
            {
                Binding childBinding=child as Binding;
                if(childBinding==null||childBinding.Mode==BindingMode.TwoWay||childBinding.Mode==BindingMode.OneWayToSource)return false;
            }
        }
        else if(priority!=null)
        {
            foreach(var child in priority.Bindings)
                if(!CanTranslate(child,target,property))return false;
            return true;
        }
        else return false;

        if(mode==BindingMode.TwoWay||mode==BindingMode.OneWayToSource)return false;
        if(mode==BindingMode.Default)
        {
            var metadata=property.GetMetadata(target.GetType()) as FrameworkPropertyMetadata;
            if(metadata!=null&&metadata.BindsTwoWayByDefault)return false;
        }
        return true;
    }
    static BindingBase Clone(BindingBase original)
    {
        Binding b=original as Binding;
        if(b!=null)
        {
            bool alreadyWrapped=b.Converter is TextConverter;
            var n=new Binding();Base(b,n);
            n.Path=b.Path;n.XPath=b.XPath;n.Mode=b.Mode;n.UpdateSourceTrigger=b.UpdateSourceTrigger;
            n.IsAsync=b.IsAsync;n.AsyncState=b.AsyncState;n.BindsDirectlyToSource=b.BindsDirectlyToSource;
            n.Converter=alreadyWrapped?b.Converter:(IValueConverter)new TextConverter(b.Converter);n.ConverterCulture=b.ConverterCulture;n.ConverterParameter=b.ConverterParameter;
            n.NotifyOnSourceUpdated=b.NotifyOnSourceUpdated;n.NotifyOnTargetUpdated=b.NotifyOnTargetUpdated;n.NotifyOnValidationError=b.NotifyOnValidationError;
            n.ValidatesOnDataErrors=b.ValidatesOnDataErrors;n.ValidatesOnExceptions=b.ValidatesOnExceptions;n.ValidatesOnNotifyDataErrors=b.ValidatesOnNotifyDataErrors;
            n.UpdateSourceExceptionFilter=b.UpdateSourceExceptionFilter;
            if(b.Source!=null)n.Source=b.Source;
            else if(b.RelativeSource!=null)n.RelativeSource=b.RelativeSource;
            else if(!string.IsNullOrEmpty(b.ElementName))n.ElementName=b.ElementName;
            foreach(var rule in b.ValidationRules)n.ValidationRules.Add(rule);
            return n;
        }
        MultiBinding m=original as MultiBinding;
        if(m!=null)
        {
            bool alreadyWrapped=m.Converter is MultiTextConverter;
            var n=new MultiBinding();Base(m,n);
            n.Mode=m.Mode;n.UpdateSourceTrigger=m.UpdateSourceTrigger;
            n.Converter=alreadyWrapped?m.Converter:(IMultiValueConverter)new MultiTextConverter(m.Converter);n.ConverterCulture=m.ConverterCulture;n.ConverterParameter=m.ConverterParameter;
            n.NotifyOnSourceUpdated=m.NotifyOnSourceUpdated;n.NotifyOnTargetUpdated=m.NotifyOnTargetUpdated;n.NotifyOnValidationError=m.NotifyOnValidationError;
            n.ValidatesOnDataErrors=m.ValidatesOnDataErrors;n.ValidatesOnExceptions=m.ValidatesOnExceptions;
            n.ValidatesOnNotifyDataErrors=m.ValidatesOnNotifyDataErrors;
            n.UpdateSourceExceptionFilter=m.UpdateSourceExceptionFilter;
            foreach(var child in m.Bindings)
            {
                BindingBase cloned=Clone(child);
                if(cloned==null)return null;
                n.Bindings.Add(cloned);
            }
            foreach(var rule in m.ValidationRules)n.ValidationRules.Add(rule);
            return n;
        }
        PriorityBinding p=original as PriorityBinding;
        if(p!=null)
        {
            var n=new PriorityBinding();Base(p,n);
            foreach(var child in p.Bindings)
            {
                BindingBase cloned=Clone(child);
                if(cloned==null)return null;
                n.Bindings.Add(cloned);
            }
            return n;
        }
        return null;
    }
    static bool Localized(BindingBase binding)
    {
        var b=binding as Binding;if(b!=null)return b.Converter is TextConverter;
        var m=binding as MultiBinding;if(m!=null)return m.Converter is MultiTextConverter;
        var p=binding as PriorityBinding;if(p==null||p.Bindings.Count==0)return false;
        foreach(var child in p.Bindings)if(!Localized(child))return false;
        return true;
    }
    sealed class TextConverter:IValueConverter
    {
        readonly IValueConverter original;
        internal TextConverter(IValueConverter original){this.original=original;}
        public object Convert(object value,Type targetType,object parameter,CultureInfo culture)
        {return Text(original==null?value:original.Convert(value,targetType,parameter,culture));}
        public object ConvertBack(object value,Type targetType,object parameter,CultureInfo culture)
        {return original==null?value:original.ConvertBack(value,targetType,parameter,culture);}
    }
    sealed class MultiTextConverter:IMultiValueConverter
    {
        readonly IMultiValueConverter original;
        internal MultiTextConverter(IMultiValueConverter original){this.original=original;}
        public object Convert(object[] values,Type targetType,object parameter,CultureInfo culture)
        {
            // Preserve the platform's unconverted MultiBinding value semantics.
            if(original!=null)return Text(original.Convert(values,targetType,parameter,culture));
            return values!=null&&values.Length==1?Text(values[0]):DependencyProperty.UnsetValue;
        }
        public object[] ConvertBack(object value,Type[] targetTypes,object parameter,CultureInfo culture)
        {return original==null?null:original.ConvertBack(value,targetTypes,parameter,culture);}
    }
}

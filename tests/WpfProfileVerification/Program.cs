using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Threading;
using System.Xml.Linq;
using WaveSync.Wpf;

internal static class Program
{
    [STAThread]
    private static int Main()
    {
        var root=Path.Combine(Path.GetTempPath(),"WaveSync-Wpf-test-"+Guid.NewGuid());
        Directory.CreateDirectory(root);
        try
        {
            var xml=XDocument.Load(Path.Combine(AppContext.BaseDirectory,"MainWindow.source.xaml"));
            var model=new DeviceItem { Id="usb",Name="Logitech",IsSelected=true };
            var store=new ProfileStore(Path.Combine(root,"profiles.json"));
            model.RestoreEnhancements(new ProfileDevice("usb","Logitech",true,50,0,125,true,-3,2,4,true));
            var bass=Make<Slider>(xml,"Value","BassDb",model);
            var mid=Make<Slider>(xml,"Value","MidDb",model);
            var treble=Make<Slider>(xml,"Value","TrebleDb",model);
            var hp=Make<Slider>(xml,"Value","HighPassHz",model);
            var eq=Make<CheckBox>(xml,"IsChecked","EqEnabled",model);
            var clip=Make<CheckBox>(xml,"IsChecked","Protect",model);
            Flush();
            Check(bass.Value==-3&&mid.Value==2&&treble.Value==4&&hp.Value==125&&eq.IsChecked==true&&clip.IsChecked==true,"saved values initialize actual bindings");
            // SetCurrentValue preserves the binding, as control input does,
            // and does not depend on mouse capture, focus, or a visible window.
            bass.SetCurrentValue(Slider.ValueProperty,5d);
            mid.SetCurrentValue(Slider.ValueProperty,-4d);
            treble.SetCurrentValue(Slider.ValueProperty,1d);
            hp.SetCurrentValue(Slider.ValueProperty,200d);
            eq.SetCurrentValue(CheckBox.IsCheckedProperty,false);
            clip.SetCurrentValue(CheckBox.IsCheckedProperty,false);
            Flush();
            Check(model.BassDb==5&&model.MidDb==-4&&model.TrebleDb==1&&model.HighPassHz==200&&!model.EqEnabled&&!model.Protect,"control changes update model without focus");
            store.Save(new("USB only",[model.Snapshot()]));
            var fresh=new DeviceItem { Id="usb",Name="Logitech",IsSelected=true };
            fresh.RestoreEnhancements(store.Load().Single().Devices.Single());
            Check(fresh.BassDb==5&&fresh.MidDb==-4&&fresh.TrebleDb==1&&fresh.HighPassHz==200&&!fresh.EqEnabled&&!fresh.Protect,"actual model snapshot round trip retains bypass and bands");
            bass.DataContext=fresh;mid.DataContext=fresh;treble.DataContext=fresh;hp.DataContext=fresh;eq.DataContext=fresh;clip.DataContext=fresh;
            Flush();
            Check(bass.Value==5&&mid.Value==-4&&treble.Value==1&&eq.IsChecked==false,"rebinding retains saved EQ");
            eq.SetCurrentValue(CheckBox.IsCheckedProperty,true);
            Flush();
            Check(fresh.EqEnabled&&fresh.BassDb==5&&fresh.MidDb==-4&&fresh.TrebleDb==1,"reenabling EQ retains stored bands");
            Console.WriteLine("WPF EQ binding and profile checks passed.");
            return 0;
        }
        finally { Directory.Delete(root,true); }
    }

    private static T Make<T>(XDocument doc,string attribute,string property,DeviceItem model) where T:FrameworkElement
    {
        var element=doc.Descendants().Single(e=>e.Name.LocalName==typeof(T).Name&&
            ((string?)e.Attribute(attribute))?.StartsWith("{Binding "+property+",",StringComparison.Ordinal)==true);
        // Instantiate the shipped binding markup without unrelated window
        // resources, code-behind or hardware. Bounds and snap settings remain.
        var clone=new XElement(element);
        // Standalone controls do not have the main window's palette resources.
        // Remove only visual resource references; keep the actual bindings,
        // slider bounds and snapping behavior under test.
        foreach (var visual in clone.Attributes().Where(a =>
            a.Value.StartsWith("{StaticResource ",StringComparison.Ordinal) &&
            (a.Name.LocalName=="Style" || a.Name.LocalName=="Foreground" || a.Name.LocalName=="Background")).ToArray())
            visual.Remove();
        clone.Attribute("Click")?.Remove();
        clone.Attribute("ValueChanged")?.Remove();
        var control=(T)XamlReader.Parse(clone.ToString());
        control.DataContext=model;
        return control;
    }
    private static void Flush()=>Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
    private static void Check(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
}

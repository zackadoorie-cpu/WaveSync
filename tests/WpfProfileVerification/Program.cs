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
            VerifyLayout(xml);
            var volume = Make<Slider>(xml, "Value", "VolumePercent", fresh);
            var delay = Make<Slider>(xml, "Value", "DelayMs", fresh);
            var loudness = Make<CheckBox>(xml, "IsChecked", "Leveling", fresh);
            var dynamics = Make<ComboBox>(xml, "SelectedIndex", "DynamicsMode", fresh);
            Flush();
            Check(volume.Value == fresh.VolumePercent && delay.Value == fresh.DelayMs &&
                  dynamics.SelectedIndex == fresh.DynamicsMode && loudness.IsChecked == fresh.Leveling,
                  "initial mixer values");
            for (int i = 0; i < 1000; ++i)
            {
                volume.SetCurrentValue(Slider.ValueProperty, (double)(i % 101));
                delay.SetCurrentValue(Slider.ValueProperty, (double)(i % 501));
                dynamics.SetCurrentValue(ComboBox.SelectedIndexProperty, i % 3);
                loudness.SetCurrentValue(CheckBox.IsCheckedProperty, i % 2 == 1);
                Flush();
                Check(fresh.VolumePercent == i % 101 && fresh.DelayMs == i % 501 &&
                      fresh.DynamicsMode == i % 3 && fresh.Leveling == (i % 2 == 1),
                      $"edit {i}: volume {volume.Value}/{fresh.VolumePercent}, delay {delay.Value}/{fresh.DelayMs}, " +
                      $"dynamics {dynamics.SelectedIndex}/{fresh.DynamicsMode}, loudness {loudness.IsChecked}/{fresh.Leveling}");
            }
            store.Save(new("Mixed", [fresh.Snapshot()]));
            Check(store.Load().Single(p => p.Name == "Mixed").Devices.Single() == fresh.Snapshot(), "full mixer persistence");
            Console.WriteLine("Passed WPF layout, 1,000 mixer changes, EQ binding and profile checks.");
            return 0;
        }
        finally { Directory.Delete(root,true); }
    }

    // Exercise the production visual tree and styles without touching Windows
    // volume, the tray, user profiles, network or native audio endpoints.
    private static void VerifyLayout(XDocument xml)
    {
        var window = xml.Root!;
        var ns = window.Name.Namespace;
        var app = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "App.source.xaml"));
        var grid = new XElement(window.Element(ns + "Grid")!);
        grid.SetAttributeValue(XNamespace.Xmlns + "x", "http://schemas.microsoft.com/winfx/2006/xaml");
        grid.AddFirst(new XElement(ns + "Grid.Resources",
            app.Root!.Element(ns + "Application.Resources")!.Elements(),
            window.Element(ns + "Window.Resources")!.Elements()));
        foreach (var attr in grid.Descendants().Attributes().Where(a =>
            a.Name.LocalName is "Click" or "ValueChanged" || a.Value == "app.ico").ToArray())
            attr.Remove();
        var view = (Grid)XamlReader.Parse(grid.ToString());
        var devices = (ItemsControl)view.FindName("DevicesList");
        var scroll = (ScrollViewer)view.FindName("MixerScroll");
        var action = (Button)view.FindName("ActionBtn");
        var notice = (Border)view.FindName("RoutingNotice");
        var include = (Button)view.FindName("IncludeDefaultBtn");
        Check(notice.Visibility == Visibility.Collapsed, "no conflict notice initially");
        notice.Visibility = Visibility.Visible;
        ((TextBlock)view.FindName("RoutingExplanation")).Text = "Windows is playing through Lenovo C02.";
        var models = Enumerable.Range(0, 32).Select(i => new DeviceItem {
            Id = $"device-{i}", Name = new string('W', 180), IsSelected = true, IsDefault = i == 0,
            IsVirtualCable = i == 1, ControlsExpanded = true, Leveling = true, EqEnabled = true,
            Protect = true, HighPassHz = 500, DynamicsMode = 2, QueueHealth = "Queue 50 ms · steady"
        }).ToArray();
        var inactive = new DeviceItem { Id="inactive", Name="Unused monitor", IsSelected=false };
        Check(!inactive.VisibleInMixer(false) && inactive.VisibleInMixer(true) && !inactive.ShowMixerControls,"inactive collapsed");
        inactive.ControlsExpanded = true;
        Check(inactive.ShowMixerControls,"inactive controls accessible");
        inactive.IsSelected = true;
        Check(inactive.VisibleInMixer(false) && inactive.DisplayOrder == 1,"selection changes list group");
        inactive.Alias = "Desk monitor";
        Check(inactive.DisplayName == "Desk monitor" && inactive.Snapshot().Name == "Unused monitor","alias preserves Windows name");
        inactive.Alias = null;
        Check(inactive.DisplayName == "Unused monitor","restored name");
        devices.ItemsSource = models;
        foreach (var size in new[] { new Size(600, 430), new Size(780, 660), new Size(1200, 800) })
        {
            view.Measure(size);
            view.Arrange(new Rect(size));
            view.UpdateLayout();
            Flush();
            Check(include.ActualWidth > 140 && include.ActualHeight >= 26, "direct speaker recovery available");
            Check(scroll.ViewportHeight > 100 && scroll.ScrollableHeight > 0, "speaker list reachable");
            Check(action.ActualWidth >= 160 && action.ActualHeight >= 36, "playback button visible");
            Check(devices.ItemContainerGenerator.ContainerFromIndex(31) != null, "last device rendered");
            var output = (FrameworkElement)devices.ItemContainerGenerator.ContainerFromIndex(2);
            Check(output.ActualHeight > 180, "expanded speaker controls visible");
            scroll.ScrollToBottom();
            view.UpdateLayout();
            Flush();
            Check(scroll.VerticalOffset > 0, "can reach last speaker");
        }

        var settings = (ScrollViewer)view.FindName("SettingsPanel");
        scroll.Visibility = Visibility.Collapsed;
        settings.Visibility = Visibility.Visible;
        var profile = (ComboBox)view.FindName("ProfileBox");
        profile.ItemsSource = new[] {"Music", "Dialogue"};
        view.Measure(new Size(600,430));
        view.Arrange(new Rect(new Size(600,430)));
        view.UpdateLayout();
        Flush();
        profile.ApplyTemplate();
        Check(profile.Template.FindName("PART_EditableTextBox",profile) is TextBox editor &&
              editor.Visibility == Visibility.Visible,"editable profile picker template");
        profile.SelectedIndex = 1;
        Flush();
        Check(profile.Text == "Dialogue","dark profile picker selection");
        profile.Text = "New profile";
        Flush();
        Check(profile.Text == "New profile","dark profile picker remains editable");
        var update = (Button)view.FindName("UpdateBtn");
        var zip = (Button)view.FindName("LocalUpdateBtn");
        Check(settings.Visibility == Visibility.Visible && update.Visibility == Visibility.Visible && zip.Visibility == Visibility.Visible && update.ActualHeight >= 24 && zip.ActualWidth > 70,"both updater paths visible in settings");
        Check(settings.ScrollableHeight > 0,"settings scrollable");
        settings.ScrollToBottom();
        view.UpdateLayout();
        Flush();
        Check(settings.VerticalOffset > 0,"all settings reachable");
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

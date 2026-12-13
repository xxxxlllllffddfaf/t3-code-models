using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace T3Models
{
    internal static class Smoke
    {
        static Window win;
        static void Assert(bool ok, string error) { if (!ok) throw new Exception(error); }
        static T Get<T>(string id) where T: class { return (T)win.FindName(id); }
        static void Click(Button b)
        {
            // Raise input through WPF, so async handlers capture the same
            // DispatcherSynchronizationContext as a real mouse click.
            b.Dispatcher.Invoke(DispatcherPriority.Input,new Action(()=>
                b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent,b))));
            Pump();
        }
        static void Pump()
        {
            win.UpdateLayout();
            win.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(()=>{}));
            System.Threading.Thread.Sleep(125);
            win.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(()=>{}));
            win.UpdateLayout();
        }
        static void Capture(string name)
        {
            Pump();
            var root=Get<Grid>("Shell");
            int width=(int)root.ActualWidth, height=(int)root.ActualHeight;
            var bitmap=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
            bitmap.Render(root);
            var enc=new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bitmap));
            using (var file=File.Create("build/"+name+".png")) enc.Save(file);
        }
        static Model Model(string id, params string[] labels)
        {
            return new Model { Name=id.ToUpperInvariant(), Id=id, Reasoning=labels.ToList() };
        }
        static void Logic()
        {
            var a=new Provider { Id="a", Driver="A", Enabled=true, Name="First", Status="ready", Models=new List<Model> { Model("alpha","low","high"),Model("bravo") } };
            var b=new Provider { Id="b", Driver="B", Enabled=false, Name="Second", Status="disabled", Models=new List<Model> { Model("alpha","x","y","z") } };
            var data=Library.All(new Snapshot { Providers=new List<Provider>{a,b} });
            var pref=new Preferences();
            Assert(data.Count==3,"models");
            Assert(Library.Select(data,pref,"ready","").Count==2,"status");
            Assert(Library.Select(data,pref,"p:b","Alpha").Count==1,"provider");
            Assert(Library.Select(data,pref,"models","ALP   first").Count==1,"search");
            pref.Stars.Add(data[0].Key);
            Assert(Library.Select(data,pref,"star","").Single().Source.Id=="a","favorite must include provider");
            pref.Sort=3;
            Assert(Library.Select(data,pref,"models","").First().Source.Id=="b","levels sort");
            Assert(Library.Count(11,"a","b","c")=="11 c" && Library.Count(21,"a","b","c")=="21 a","plural");
        }
        [STAThread]
        public static int Main(string[] args)
        {
            try
            {
                Logic();
                var app=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
                var data=Catalog.Cached();
                if (data==null || !data.Providers.Any(x=>x.Models.Count>0)) throw new Exception("Open the app once to populate the local cache");
                data.Live=true;
                var prefs=new Preferences();
                var browser=new Browser(prefs,data,null);
                win=browser.Window;
                win.WindowStartupLocation=WindowStartupLocation.Manual;
                win.Left=-10000; win.Top=-10000; win.ShowActivated=false; win.ShowInTaskbar=false;
                win.Show();
                win.Width=1236; win.Height=820;
                Capture("grid");
                var rows=Get<Grid>("Rows");
                Assert(rows.Children.Count==Library.All(data).Count,"count");
                var query=Get<TextBox>("Query");
                query.Text="   N_o_S_u_c_h_M_o_d_e_l_";
                Assert(rows.Children.Count==0 && Get<StackPanel>("Empty").IsVisible,"empty search");
                Click(Get<Button>("Clear"));
                Assert(rows.Children.Count>0,"clear");
                Click((Button)((Grid)rows.Children[0]).Children[0]);
                Assert(Get<Grid>("Overlay").IsVisible,"open details");
                Capture("details");
                Click(Get<Button>("Dismiss"));
                Assert(!Get<Grid>("Overlay").IsVisible,"close details");
                Click((Button)Get<StackPanel>("LibraryNav").Children[1]);
                Assert(rows.Children.Count==Library.All(data).Count(x=>x.Ready),"ready filter");
                prefs.Table=true;
                Click((Button)Get<StackPanel>("LibraryNav").Children[0]);
                Capture("list");
                win.Width=835; win.Height=555;
                Capture("compact");
                prefs.Table=false;
                Click((Button)Get<StackPanel>("LibraryNav").Children[0]);
                Capture("compact-tiles");
                Click((Button)Get<StackPanel>("ProviderNav").Children[0]);
                Assert(rows.Children.Count>0 && rows.Children.Count < Library.All(data).Count,"provider filter");
                win.Close();
                var offline=new Browser(prefs,new Snapshot { Providers=new List<Provider>(), Warning="Нет связи с T3 Code." },null);
                win=offline.Window;
                win.WindowStartupLocation=WindowStartupLocation.Manual;
                win.Left=-10000;win.Top=-10000;win.ShowInTaskbar=false;win.ShowActivated=false;win.Show();
                Pump();
                Assert(Get<Border>("Notice").IsVisible && Get<StackPanel>("Empty").IsVisible,"offline");
                win.Close();
                if (args.Contains("--live"))
                {
                    var live = new Browser(prefs,data,Catalog.Load);
                    win=live.Window;
                    win.WindowStartupLocation=WindowStartupLocation.Manual;
                    win.Left=-10000; win.Top=-10000; win.ShowActivated=false; win.ShowInTaskbar=false;
                    win.Show();
                    var refresh=Get<Button>("Refresh");
                    foreach (var run in new[] {"inspect","refresh"})
                    {
                        if (run=="refresh") Click(refresh);
                        var deadline=DateTime.UtcNow.AddSeconds(150);
                        while (!refresh.IsEnabled && DateTime.UtcNow<deadline) Pump();
                        Assert(refresh.IsEnabled && !Get<Border>("Notice").IsVisible,run+" failed");
                        Console.WriteLine(run+" "+Get<TextBlock>("Connection").Text+" "+Get<TextBlock>("Subtitle").Text);
                    }
                    win.Close();
                }
                app.Shutdown();
                Console.WriteLine("OK. Catalog, selection, duplicates, favorites, sorting, search, details, no data, responsive views.");
                return 0;
            }
            catch(Exception e) { Console.WriteLine(e); return 1; }
        }
    }
}

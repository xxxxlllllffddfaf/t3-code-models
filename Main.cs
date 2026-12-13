using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

[assembly: AssemblyTitle("T3 Code Models")]
[assembly: AssemblyProduct("T3 Code Models")]
[assembly: AssemblyDescription("Локальный каталог моделей для T3 Code")]
[assembly: AssemblyVersion("2.0.0.0")]
[assembly: AssemblyFileVersion("2.0.0.0")]

namespace T3Models
{
    internal sealed partial class Browser
    {
        const string White = "#F2F1F7", Muted = "#A4A6B7", Soft = "#8B8D9F",
            Accent = "#C4ADFF", Green = "#63DCAC", Edge = "#30313B";
        readonly Window win;
        readonly Preferences prefs;
        readonly TextBox query;
        readonly Grid rows;
        readonly ScrollViewer scroll;
        readonly DispatcherTimer toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.4) };
        readonly DispatcherTimer redrawTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(95) };
        Snapshot current;
        List<Entry> all = new List<Entry>();
        string section = "models";
        Entry details;
        bool busy, compact, narrow, closed;
        int columns;
        readonly Func<bool,Snapshot> reader;
        public Window Window { get { return win; } }

        public Browser(Preferences preferences, Snapshot snapshot, Func<bool,Snapshot> load)
        {
            prefs = preferences;
            reader = load;
            current = snapshot ?? new Snapshot { Providers=new List<Provider>() };
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Main.xaml"))
                win = (Window)XamlReader.Load(stream);
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico"))
                win.Icon = BitmapFrame.Create(stream,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
            var work = SystemParameters.WorkArea;
            win.Width = Math.Min(win.Width,work.Width-32);
            win.Height = Math.Min(win.Height,work.Height-36);
            win.MinWidth = Math.Min(win.MinWidth,work.Width);
            win.MinHeight = Math.Min(win.MinHeight,work.Height);
            query = Get<TextBox>("Query");
            rows = Get<Grid>("Rows");
            scroll = Get<ScrollViewer>("Scroll");
            Get<ContentControl>("Brand").Content = Art.Logo(32);
            Get<ContentControl>("Lens").Content = Art.Icon("search",18,Muted);
            Setup("Minimize", Art.Icon("min",15,Muted), () => SystemCommands.MinimizeWindow(win));
            Setup("Maximize", Art.Icon("max",15,Muted), () => {
                if (win.WindowState==WindowState.Maximized) SystemCommands.RestoreWindow(win);
                else SystemCommands.MaximizeWindow(win);
            });
            Setup("Exit",Art.Icon("x",18,Muted),win.Close);
            win.StateChanged += delegate {
                bool full = win.WindowState==WindowState.Maximized;
                Get<Grid>("Shell").Margin = new Thickness(full ? SystemParameters.WindowResizeBorderThickness.Left + 4 : 0);
                Get<Button>("Maximize").Content = Art.Icon(full ? "restore" : "max",15,Muted);
                Get<Button>("Maximize").ToolTip = full ? "Восстановить" : "Развернуть";
            };
            Setup("Clear",Art.Icon("x",17,Muted),() => { query.Clear(); query.Focus(); });
            Setup("Open",LabelIcon("Открыть T3 Code","open","#DFDEE9",true),Open);
            Setup("Refresh",null,() => Reload(true));
            Setup("Tiles",null,() => SetView(false));
            Setup("List",null,() => SetView(true));
            Setup("Sort",null,ToggleMenu);
            Get<Popup>("Choices").PlacementTarget = Get<Button>("Sort");
            Setup("Dismiss",Art.Icon("x",20,Muted),HideDetails);
            Get<Border>("Backdrop").MouseLeftButtonDown += delegate { HideDetails(); };
            Get<Button>("Reset").Click += delegate {
                if (query.Text.Length>0) query.Clear();
                else if (all.Count==0 && !current.Live) Open();
                else if (all.Count==0) Reload(true);
                else Navigate("models");
            };
            query.TextChanged += delegate {
                bool clear = query.Text.Length==0;
                Show("Clear",!clear); Show("KeyHint", clear && !compact); Show("Placeholder",clear);
                Draw(true);
            };
            query.IsKeyboardFocusedChanged += delegate {
                Get<Border>("SearchBorder").BorderBrush = Art.Ink(query.IsKeyboardFocused ? "#AF96F2" : Edge);
            };
            toastTimer.Tick += delegate { toastTimer.Stop(); Show("Toast",false); };
            redrawTimer.Tick += delegate { redrawTimer.Stop(); Draw(false); };
            scroll.SizeChanged += delegate { Resize(); };
            win.PreviewKeyDown += OnKey;
            win.Loaded += delegate {
                Resize();
                Bind();
                if (reader != null) Reload(false);
            };
            win.Closed += delegate { closed = true; toastTimer.Stop(); redrawTimer.Stop(); };
        }

        T Get<T>(string name) where T:class { return (T)win.FindName(name); }
        void Show(string name, bool on) { Get<UIElement>(name).Visibility = on ? Visibility.Visible : Visibility.Collapsed; }
        void Text(string id, string value) { Get<TextBlock>(id).Text=value; }
        void Setup(string id, object content, Action click)
        {
            var b=Get<Button>(id);
            b.Content=content;
            AutomationProperties.SetName(b,b.ToolTip as string ?? (id=="Open" ? "Открыть T3 Code" : id));
            b.Click += delegate { click(); };
        }
        static void At(Grid parent, UIElement child, int col, int row=0)
        {
            Grid.SetColumn(child,col); Grid.SetRow(child,row); parent.Children.Add(child);
        }
        static void Widths(Grid parent, params double[] values)
        {
            foreach (double v in values) parent.ColumnDefinitions.Add(new ColumnDefinition {
                Width= v<0 ? new GridLength(-v,GridUnitType.Star) : new GridLength(v) });
        }
        static StackPanel Line() { return new StackPanel { Orientation=Orientation.Horizontal, VerticalAlignment=VerticalAlignment.Center }; }
        static TextBlock Label(string value,double size,string color,bool bold=false)
        {
            return new TextBlock { Text=value, FontSize=size, Foreground=Art.Ink(color),
                FontWeight=bold ? FontWeights.SemiBold : FontWeights.Normal, TextTrimming=TextTrimming.CharacterEllipsis,
                VerticalAlignment=VerticalAlignment.Center };
        }
        static FrameworkElement LabelIcon(string value,string icon,string color,bool right=false)
        {
            var p=Line(); var graphic=Art.Icon(icon,17,color);
            graphic.Margin = right ? new Thickness(10,0,0,0) : new Thickness(0,0,9,0);
            if (!right) p.Children.Add(graphic);
            p.Children.Add(Label(value,13.3,color,true));
            if (right) p.Children.Add(graphic);
            return p;
        }
        void Toast(string message)
        {
            Text("ToastText",message);
            Show("Toast",true); toastTimer.Stop(); toastTimer.Start();
        }
        void OnKey(object sender,KeyEventArgs e)
        {
            if (e.Key==Key.Escape)
            {
                if (Get<Popup>("Choices").IsOpen) Get<Popup>("Choices").IsOpen=false;
                else if (details!=null) HideDetails();
                else if (query.Text.Length>0) query.Clear();
                else return;
            }
            else if (e.Key==Key.K && Keyboard.Modifiers==ModifierKeys.Control)
            {
                if (details!=null) HideDetails();
                query.Focus(); query.SelectAll();
            }
            else if (e.Key==Key.F5) Reload(true);
            else if (e.Key==Key.C && Keyboard.Modifiers==ModifierKeys.Control && details!=null) Copy(details);
            else return;
            e.Handled=true;
        }
        void Copy(Entry item)
        {
            try { Clipboard.SetText(item.Model.Id); Toast("ID скопирован  ·  " + item.Model.Id); }
            catch (System.Runtime.InteropServices.COMException) { Toast("Буфер обмена занят. Повторите попытку."); }
        }
        void Save() { if (!prefs.Save()) Toast("Не удалось сохранить настройки окна."); }

        async void Open()
        {
            try { Catalog.OpenT3(); }
            catch (Exception) { Toast("Не удалось открыть T3 Code. Проверьте установку приложения."); return; }
            if (current.Live) return;
            Toast("Открываем T3 Code…");
            await Task.Delay(3500);
            if (!closed && !current.Live) Reload(false);
        }

        async void Reload(bool refresh)
        {
            if (busy || reader==null) return;
            busy=true;
            UpdateState();
            try
            {
                // Finish revoking the temporary session even if the window closes.
                var tcs = new TaskCompletionSource<Snapshot>();
                var thread = new Thread(delegate() {
                    try { tcs.SetResult(reader(refresh)); }
                    catch (Exception ex) { tcs.SetException(ex); }
                });
                thread.Start();
                current=await tcs.Task;
                if (closed) return;
                if (refresh && current.Live && String.IsNullOrEmpty(current.Warning)) Toast("Каталог обновлён");
            }
            catch (Exception) { current.Live=false; current.Warning="Не удалось обновить каталог. Повторите попытку."; }
            finally
            {
                busy=false;
                if (!closed) Bind();
            }
        }
        void UpdateState()
        {
            Get<Button>("Refresh").IsEnabled=!busy;
            Get<Button>("Refresh").Content=LabelIcon(busy ? "Обновление…" : "Обновить","refresh","#251946");
            Get<Ellipse>("LiveDot").Fill=Art.Ink(busy ? Accent : current.Live ? Green : "#DDB173");
            Text("Connection",busy ? "Синхронизация…" : current.Live ? "T3 Code на связи" : "Автономный режим");
            DateTime stamp=current.UpdatedUtc.ToLocalTime();
            Text("LastSync",current.UpdatedUtc==default(DateTime) ? (busy?"Читаем каталог":"Нет сохранённых данных") :
                (current.Live?"Обновлено ":"Снимок ") + stamp.ToString(stamp.Date==DateTime.Today?"HH:mm":"dd.MM  HH:mm"));
            Show("Notice",!String.IsNullOrWhiteSpace(current.Warning));
            Text("NoticeText",current.Warning ?? "");
            if (all.Count==0) EmptyState();
        }
        void Bind()
        {
            all=Library.All(current);
            if (section.StartsWith("p:") && !all.Any(x => "p:" + x.Source.Id == section)) section="models";
            UpdateState();
            Navigation();
            Draw(false);
            if (details!=null)
            {
                var same=all.FirstOrDefault(e=>e.Key==details.Key);
                if (same==null) HideDetails(); else Details(same);
            }
        }

        void Navigate(string key)
        {
            section=key;
            query.Clear();
            Navigation();
            Draw(true);
        }
        void Navigation()
        {
            var nav=Get<StackPanel>("LibraryNav"); nav.Children.Clear();
            NavItem(nav,"models","Все модели",all.Count,"models");
            NavItem(nav,"ready","Доступные",all.Count(x=>x.Ready),"ready");
            NavItem(nav,"star","Избранное",all.Count(x=>prefs.Stars.Contains(x.Key)),"star");
            var list=Get<StackPanel>("ProviderNav"); list.Children.Clear();
            foreach (var p in current.Providers.Where(p=>p.Models.Count>0).OrderByDescending(p=>p.Enabled && p.Status=="ready"))
                NavItem(list,"p:"+p.Id,p.Name,p.Models.Count,Library.Brand(p),p.Id);
            if (all.Count==0)
            {
                var empty=Label("Нет моделей",13,Soft); empty.Margin=new Thickness(13,0,0,0); list.Children.Add(empty);
            }
            ViewButtons();
            SortLabel();
        }
        void NavItem(Panel parent,string key,string title,int count,string icon,string providerId=null)
        {
            bool active = key==section;
            var grid = new Grid();
            Widths(grid,22,-1,30);
            At(grid,providerId==null ? Art.Icon(icon,18.5,active?Accent:Muted) : Art.Mark(icon,19),0);
            var name=Label(title,13.8,active?Accent:"#D6D6DF",active);
            name.Margin=new Thickness(10,0,0,1);
            At(grid,name,1);
            var n=Label(count.ToString(),12.5,active?Accent:Soft,active);
            n.HorizontalAlignment=HorizontalAlignment.Right;
            At(grid,n,2);
            var b = new Button { Content=grid, HorizontalContentAlignment=HorizontalAlignment.Stretch, Height=41,
                Background=Art.Ink(active?"#322A47":"#00000000"), Margin=new Thickness(0,0,0,3), Padding=new Thickness(11,0,13,0) };
            AutomationProperties.SetName(b,title+" "+count);
            if (providerId!=null) b.ToolTip=title+"  ·  "+providerId;
            b.Click += delegate { Navigate(key); };
            parent.Children.Add(b);
        }

        void SetView(bool table)
        {
            if (prefs.Table==table) return;
            prefs.Table=table; Save(); ViewButtons(); Draw(true);
        }
        void ViewButtons()
        {
            foreach (string id in new [] { "Tiles","List" })
            {
                bool active = (id=="List")==prefs.Table;
                Button b=Get<Button>(id);
                b.Content=Art.Icon(id=="List"?"list":"grid",18,active?Accent:Muted);
                b.Background=Art.Ink(active?"#393247":"#00000000");
            }
        }

        void SortLabel()
        {
            var p=Line(); p.Children.Add(Art.Icon("sort",16.5,"#CDCDD9"));
            if (!compact)
            {
                var name=Label(Library.SortNames[prefs.Sort],13,"#DEDEEA");
                name.Margin=new Thickness(9,0,10,1); p.Children.Add(name);
                p.Children.Add(Art.Icon("down",15,Muted));
            }
            Get<Button>("Sort").Content=p;
            Get<Button>("Sort").ToolTip="Сортировка · "+Library.SortNames[prefs.Sort];
            AutomationProperties.SetName(Get<Button>("Sort"),"Сортировка");
        }
        void ToggleMenu()
        {
            var options=Get<StackPanel>("SortOptions");
            var popup=Get<Popup>("Choices");
            if (popup.IsOpen) { popup.IsOpen=false; return; }
            options.Children.Clear();
            foreach (var i in Enumerable.Range(0,Library.SortNames.Length))
            {
                var grid=new Grid();
                Widths(grid,-1,20);
                At(grid,Label(Library.SortNames[i],13,i==prefs.Sort?Accent:White),0);
                if (i==prefs.Sort) At(grid,Art.Icon("check",16,Accent),1);
                var b=new Button { Content=grid, HorizontalContentAlignment=HorizontalAlignment.Stretch, Height=36, Padding=new Thickness(10,0,8,0) };
                AutomationProperties.SetName(b,Library.SortNames[i]);
                b.Click += delegate { popup.IsOpen=false; prefs.Sort=i; Save(); SortLabel(); Draw(true); };
                options.Children.Add(b);
            }
            popup.IsOpen=true;
        }
        void Resize()
        {
            double w=scroll.ActualWidth;
            if (w<=0) return;
            bool small=w<740;
            bool slim=w<820;
            int count=Math.Max(1,Math.Min(6,(int)((w+3)/270)));
            if (small==compact && narrow==slim && count==columns) return;
            compact=small; narrow=slim; columns=count;
            Show("KeyHint",query.Text.Length==0 && !compact);
            Get<TextBlock>("Placeholder").Text=compact?"Поиск моделей":"Поиск по названию, ID или провайдеру";
            SortLabel();
            redrawTimer.Stop(); redrawTimer.Start();
        }

        void Draw(bool top)
        {
            var visible=Library.Select(all,prefs,section,query.Text);
            var provider=current.Providers.FirstOrDefault(p=>"p:"+p.Id==section);
            string title=provider!=null ? provider.Name : section=="ready" ? "Доступные" :
                section=="star" ? "Избранное" : "Каталог моделей";
            Text("TitleText",title);
            var n=visible.Count;
            string summary=Library.Count(n,"модель","модели","моделей");
            if (query.Text.Trim().Length>0) summary="Найдено "+ n + " из " + all.Count;
            if (section!="ready") summary+="    ·    Доступно "+visible.Count(x=>x.Ready);
            if (provider==null && n>0) summary+="    ·    "+Library.Count(visible.Select(x=>x.Source.Id).Distinct().Count(),"провайдер","провайдера","провайдеров");
            if (provider!=null && !String.IsNullOrEmpty(provider.Version)) summary+="    ·    v"+provider.Version;
            Text("Subtitle",summary);
            var header=Get<Grid>("ColumnNames");
            Show("ColumnNames",prefs.Table && n>0);
            if (prefs.Table) Header(header);
            rows.Children.Clear(); rows.ColumnDefinitions.Clear(); rows.RowDefinitions.Clear();
            int cols=prefs.Table?1:Math.Max(1,columns);
            for (int c=0;c<cols;c++)
            {
                if (c>0) Widths(rows,13);
                Widths(rows,-1);
            }
            for (int i=0;i<n;i++)
            {
                if (i%cols==0) rows.RowDefinitions.Add(new RowDefinition { Height=GridLength.Auto });
                At(rows,prefs.Table ? Row(visible[i]) : Tile(visible[i]),2*(i%cols),i/cols);
            }
            Show("Empty",n==0);
            if (n==0) EmptyState();
            if (top) scroll.ScrollToTop();
        }
        void EmptyState()
        {
            bool search=query.Text.Length>0;
            bool first=all.Count==0 && !search;
            bool loading=busy && first;
            Get<ContentControl>("EmptyIcon").Content=Art.Icon(search?"search":first?"models":"star",36,Accent);
            Text("EmptyTitle",loading?"Загружаем каталог…":search?"Ничего не найдено":first?"Каталог пуст":
                section=="star"?"В избранном пока пусто":"Нет доступных моделей");
            Text("EmptyHint",loading?"":search?"Попробуйте другое название, ID или имя провайдера.":
                first ? (current.Live ? "Включите провайдера в настройках T3 Code." : "Для первой загрузки запустите T3 Code.") :
                section=="star"?"Нажмите звезду рядом с моделью, чтобы сохранить её здесь.":"Проверьте вход в настройках провайдеров T3 Code.");
            Show("Reset",!loading);
            Get<Button>("Reset").Content=search?"Сбросить поиск":first?(current.Live?"Обновить":"Открыть T3 Code"):"Все модели";
        }
    }

    internal static class Program
    {
        [STAThread]
        public static void Main()
        {
            var app=new Application();
            var browser=new Browser(Preferences.Read(),Catalog.Cached(),Catalog.Load);
            app.Run(browser.Window);
        }
    }
}

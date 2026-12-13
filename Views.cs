using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace T3Models
{
    internal sealed partial class Browser
    {
        void Favorite(Entry item)
        {
            if (!prefs.Stars.Remove(item.Key)) prefs.Stars.Add(item.Key);
            Save();
            Navigation();
            Draw(false);
            if (details!=null) Details(item);
        }

        Button Small(string icon, string label, Action click, bool filled=false)
        {
            var b=new Button { Width=30, Height=30, Content=Art.Icon(icon,17,filled?"#FFCF74":Muted,filled), ToolTip=label };
            AutomationProperties.SetName(b,label);
            b.Click+=delegate(object sender,RoutedEventArgs e) { e.Handled=true; click(); };
            return b;
        }

        Button Star(Entry item)
        {
            bool yes=prefs.Stars.Contains(item.Key);
            return Small("star",yes?"Убрать из избранного":"В избранное",()=>Favorite(item),yes);
        }
        FrameworkElement State(Entry item)
        {
            bool ready = item.Ready;
            string fg=ready ? "#75DDB1" : item.Source.Status=="unauthenticated" ? "#EDBA78" : "#B2B4C1";
            var p=Line();
            p.Children.Add(new Ellipse { Width=6, Height=6, Fill=Art.Ink(fg), Margin=new Thickness(0,1,7,0) });
            p.Children.Add(Label(item.Status,12,fg,true));
            var pill=new Border { Background=Art.Ink(ready?"#18322D":"#2A2B35"), CornerRadius=new CornerRadius(10),
                Child=p, Padding=new Thickness(9,3,10,4), HorizontalAlignment=HorizontalAlignment.Left, VerticalAlignment=VerticalAlignment.Center };
            pill.ToolTip = current.Live ? "Статус провайдера в T3 Code" : "Статус на момент сохранения каталога";
            return pill;
        }

        FrameworkElement Levels(Entry item)
        {
            var levels=item.Model.Reasoning;
            int n=levels.Count;
            if (n==0) return Label("По умолчанию",12,Muted);
            var p=Line();
            var meter=Line(); meter.Height=15; meter.Margin=new Thickness(0,0,8,1);
            for (int i=0;i<4;i++)
                meter.Children.Add(new Border { Background=Art.Ink(Accent), CornerRadius=new CornerRadius(1),
                    Opacity=(.53+.15*i), Width=3, Height=5+3*i, VerticalAlignment=VerticalAlignment.Bottom,
                    Margin=new Thickness(0,0,2,0) });
            p.Children.Add(meter);
            p.Children.Add(Label(Library.Count(n,"уровень","уровня","уровней"),12.5,"#C2C1D0"));
            p.ToolTip="Уровни рассуждения\n"+String.Join("  ·  ",levels);
            return p;
        }

        TextBlock Identifier(Entry item)
        {
            var id=Label(item.Model.Id,12.5,Muted);
            id.FontFamily=new FontFamily("Consolas");
            id.ToolTip=item.Model.Id;
            return id;
        }

        // Separate action buttons share a grid with the main surface, so they
        // remain independently reachable via Tab and never open the details.
        Grid Container(Entry item, Grid body, bool tile)
        {
            var outer=new Grid { Margin=new Thickness(0,0,0,tile?13:6) };
            var surface=new Button { HorizontalContentAlignment=HorizontalAlignment.Stretch, Content=body,
                Background=Art.Ink(tile?"#1B1C24":"#191A21"), BorderBrush=Art.Ink(tile?"#2F303B":"#272832") };
            AutomationProperties.SetName(surface,item.Model.Name+" · "+item.Source.Name+" · "+item.Status);
            surface.Click += delegate { Details(item); };
            surface.MouseEnter += delegate { surface.BorderBrush=Art.Ink("#51475F"); };
            surface.MouseLeave += delegate { surface.BorderBrush=Art.Ink(tile?"#2F303B":"#272832"); };
            outer.Children.Add(surface);
            var star=Star(item);
            var copy=Small("copy","Копировать ID",()=>Copy(item));
            star.HorizontalAlignment=copy.HorizontalAlignment=HorizontalAlignment.Right;
            star.VerticalAlignment=copy.VerticalAlignment=tile?VerticalAlignment.Top:VerticalAlignment.Center;
            star.Margin=tile?new Thickness(0,12,12,0):new Thickness(0,0,11,0);
            copy.Margin=tile?new Thickness(0,75,12,0):new Thickness(0,0,45,0);
            outer.Children.Add(star); outer.Children.Add(copy);
            return outer;
        }
        Grid Tile(Entry item)
        {
            var body=new Grid { Margin=new Thickness(17,13,16,14) };
            foreach (int h in new[]{30,35,22,44})
                body.RowDefinitions.Add(new RowDefinition { Height=new GridLength(h) });
            var brand=new Grid { Margin=new Thickness(0,0,32,0) };
            Widths(brand,27,-1);
            At(brand,Art.Badge(item.Family,27),0);
            var provider=Label(item.Source.Name,12.7,"#C1C3D0",true);
            provider.Margin=new Thickness(9,0,0,0);
            provider.ToolTip=item.Source.Id;
            At(brand,provider,1); At(body,brand,0);
            var title=Label(item.Model.Name,17.4,White,true);
            title.Margin=new Thickness(0,6,0,0);
            title.ToolTip=item.Model.Name;
            At(body,title,0,1);
            var id=Identifier(item);
            id.Margin=new Thickness(0,0,29,0);
            At(body,id,0,2);
            var info=new Grid { VerticalAlignment=VerticalAlignment.Bottom };
            Widths(info,-1,-1);
            At(info,State(item),0);
            var levels=Levels(item);
            levels.HorizontalAlignment=HorizontalAlignment.Right;
            At(info,levels,1);
            At(body,info,0,3);
            return Container(item,body,true);
        }

        void TableColumns(Grid grid)
        {
            Widths(grid,-1.7,-1,narrow?0:137,106,68);
        }
        void Header(Grid grid)
        {
            grid.Children.Clear(); grid.ColumnDefinitions.Clear();
            grid.Margin=new Thickness(17,0,32,11);
            TableColumns(grid);
            int i=0;
            foreach (var t in new[]{"Модель","Провайдер","Рассуждение","Статус"})
            {
                if (!narrow || i!=2) At(grid,Label(t,12.5,Muted,true),i);
                i++;
            }
        }
        Grid Row(Entry item)
        {
            var body=new Grid { Margin=new Thickness(16,0,14,0), Height=63 };
            TableColumns(body);
            var name=new Grid { Margin=new Thickness(0,0,10,0) };
            Widths(name,37,-1);
            At(name,Art.Badge(item.Family,35),0);
            var names=new StackPanel { VerticalAlignment=VerticalAlignment.Center, Margin=new Thickness(11,0,0,0) };
            var title=Label(item.Model.Name,14.4,White,true);
            title.ToolTip=item.Model.Name;
            names.Children.Add(title);
            var id=Identifier(item); id.Margin=new Thickness(0,3,0,0);
            names.Children.Add(id);
            At(name,names,1);
            At(body,name,0);
            var source=Label(item.Source.Name,13.3,"#D4D4DF");
            source.Margin=new Thickness(0,0,8,0); source.ToolTip=item.Source.Id;
            At(body,source,1);
            if (!narrow) At(body,Levels(item),2);
            At(body,State(item),3);
            return Container(item,body,false);
        }

        static FrameworkElement Heading(string name)
        {
            var header=Label(name,12.5,Muted,true);
            header.Margin=new Thickness(0,24,0,9);
            return header;
        }
        void HideDetails()
        {
            Show("Overlay",false);
            Get<Grid>("Body").IsEnabled=true;
            details=null;
            query.Focus();
        }
        void Details(Entry item)
        {
            details=item;
            var panel=Get<StackPanel>("Details");
            panel.Children.Clear();
            var row=new Grid();
            Widths(row,48,-1);
            At(row,Art.Badge(item.Family,46),0);
            var state=State(item); state.HorizontalAlignment=HorizontalAlignment.Right; At(row,state,1);
            panel.Children.Add(row);
            var title=Label(item.Model.Name,24,White,true);
            title.TextWrapping=TextWrapping.Wrap; title.Margin=new Thickness(0,15,0,0); panel.Children.Add(title);
            panel.Children.Add(Heading("ID модели"));
            var id=Identifier(item);
            id.FontSize=14; id.Foreground=Art.Ink(White); id.TextWrapping=TextWrapping.Wrap;
            var line=new Grid();
            Widths(line,-1,37); At(line,id,0);
            At(line,Small("copy","Копировать ID (Ctrl+C)",()=>Copy(item)),1);
            panel.Children.Add(new Border { Child=line,Background=Art.Ink("#121318"), CornerRadius=new CornerRadius(8), Padding=new Thickness(12,6,5,6) });
            panel.Children.Add(Heading("Провайдер"));
            var source=Label(item.Source.Name + (String.IsNullOrEmpty(item.Source.Version) ? "" : "   ·   v"+item.Source.Version),15,White,true);
            source.TextWrapping=TextWrapping.Wrap;
            panel.Children.Add(source);
            var code=Label(item.Source.Id,12.5,Muted);
            code.FontFamily=new FontFamily("Consolas");
            code.Margin=new Thickness(0,4,0,0); code.TextWrapping=TextWrapping.Wrap;
            panel.Children.Add(code);
            panel.Children.Add(Heading("Уровни рассуждения"));
            var levels=new WrapPanel();
            foreach (var level in item.Model.Reasoning)
            {
                var tag=Label(level,13,Accent,true);
                tag.MaxWidth=280; tag.TextWrapping=TextWrapping.Wrap;
                levels.Children.Add(new Border { Child=tag, CornerRadius=new CornerRadius(6), Background=Art.Ink("#302A44"),
                    Margin=new Thickness(0,0,7,7), Padding=new Thickness(11,5,11,6) });
            }
            if (levels.Children.Count==0) levels.Children.Add(Label("Провайдер не указал уровни",13,Muted));
            panel.Children.Add(levels);
            if (!item.Ready || !current.Live)
            {
                var note=Label(!current.Live?"Статус из сохранённого каталога. Для проверки откройте T3 Code и обновите список." :
                    item.Source.Status=="disabled"?"Провайдер отключён. Включите его в настройках T3 Code.":
                    "Проверьте подключение и вход в аккаунт провайдера в настройках T3 Code.",13,Muted);
                note.TextWrapping=TextWrapping.Wrap;
                note.Margin=new Thickness(0,14,0,0);
                panel.Children.Add(note);
            }
            bool starred=prefs.Stars.Contains(item.Key);
            var fav=new Button { Content=LabelIcon(starred?"Убрать из избранного":"Добавить в избранное","star",starred?"#FFD68F":White),
                Height=42, Margin=new Thickness(0,28,0,10), BorderBrush=Art.Ink("#3E3E4B"), Background=Art.Ink("#23242F") };
            fav.Click+=delegate { Favorite(item); };
            panel.Children.Add(fav);
            var copy=new Button { Content=LabelIcon("Копировать ID","copy","#211736"), Height=42, Background=Art.Ink(Accent) };
            copy.Click+=delegate { Copy(item); };
            panel.Children.Add(copy);
            Show("Overlay",true);
            Get<Grid>("Body").IsEnabled=false;
            Get<Button>("Dismiss").Focus();
        }
    }
}

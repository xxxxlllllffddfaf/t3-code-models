using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace T3Models
{
    internal static class Art
    {
        static readonly Dictionary<string, SolidColorBrush> Palette = new Dictionary<string, SolidColorBrush>();
        public static SolidColorBrush Ink(string hex)
        {
            SolidColorBrush b;
            if (Palette.TryGetValue(hex, out b)) return b;
            b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            return Palette[hex] = b;
        }

        static readonly Dictionary<string, string> Icons = new Dictionary<string,string> {
            {"models", "M12,2 L22,7 12,12 2,7 Z M2,12 L12,17 22,12 M2,17 L12,22 22,17"},
            {"ready", "M22,12 A10,10 0 1 1 2,12 A10,10 0 1 1 22,12 M7.5,12 L10.5,15 16.8,8.7"},
            {"star", "M12,2 L15.16,8.43 22.25,9.45 17.12,14.45 18.33,21.5 12,18.16 5.67,21.5 6.88,14.45 1.75,9.45 8.84,8.43 Z"},
            {"copy", "M10,8 H19 Q21,8 21,10 V19 Q21,21 19,21 H10 Q8,21 8,19 V10 Q8,8 10,8 Z M15.5,5 V4.5 Q15.5,3 14,3 H5 Q3,3 3,5 V14 Q3,15.5 4.5,15.5 H5"},
            {"open", "M13,4 H20 V11 M20,4 L10.5,13.5 M9,5 H6 Q4,5 4,7 V18 Q4,20 6,20 H17 Q19,20 19,18 V15"},
            {"refresh", "M3,10 A9,9 0 0 1 18.5,5.8 L21,8 M21,3 V8 H16 M21,14 A9,9 0 0 1 5.5,18.2 L3,16 M3,21 V16 H8"},
            {"search", "M18,10.5 A7.5,7.5 0 1 1 3,10.5 A7.5,7.5 0 1 1 18,10.5 M16,16 L21.5,21.5"},
            {"sort", "M7,3 V21 M3,7 L7,3 11,7 M17,21 V3 M13,17 L17,21 21,17"},
            {"down", "M6,9 L12,15 18,9"},
            {"list", "M4,5 H4.2 M9,5 H21 M4,12 H4.2 M9,12 H21 M4,19 H4.2 M9,19 H21"},
            {"grid", "M3,3 H10 V10 H3 Z M14,3 H21 V10 H14 Z M3,14 H10 V21 H3 Z M14,14 H21 V21 H14 Z"},
            {"x", "M6,6 L18,18 M18,6 L6,18"},
            {"min", "M4,12 H20"},
            {"max", "M5,5 H19 V19 H5 Z"},
            {"restore", "M8,8 V5 H19 V16 H16 M5,8 H16 V19 H5 Z"},
            {"check", "M4,12 L9.5,17.5 20,6.5"},
            {"bolt", "M14,2 L4,14 H11 L10,22 20,10 H13 Z"},
            {"fx", "M4,17 L8,7 Q9,4 12,4 M4,10 H12 M13,12 L20,20 M20,12 L13,20"},
            {"pi", "M3,8 Q4,6 7,6 H21 M10,6 Q10,18 7,20 M16,6 V17 Q16,21 21,19"},
            {"kiro", "M4,18 V11 A8,8 0 0 1 20,11 V20 L16,18 12,20 8,18 4,20 Z M9,11 V13 M15,11 V13"}
        };
        static Path Shape(string path, Brush stroke, Brush fill, double width = 1.7)
        {
            return new Path { Data = Geometry.Parse(path), Stroke = stroke, Fill = fill, StrokeThickness = width,
                StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
        }
        static Viewbox Fit(UIElement content, double size)
        {
            return new Viewbox { Width = size, Height = size, Child = content, IsHitTestVisible = false };
        }
        public static FrameworkElement Icon(string id, double size, string color, bool solid = false)
        {
            var c = new Canvas { Width = 24, Height = 24 };
            c.Children.Add(Shape(Icons[id], Ink(color), solid ? Ink(color) : null,
                id == "min" || id == "max" || id == "restore" ? 1.5 : 1.8));
            return Fit(c, size);
        }
        static LinearGradientBrush Fade(string a, string b, double angle = 45)
        {
            return new LinearGradientBrush(Ink(a).Color, Ink(b).Color, angle);
        }

        public static FrameworkElement Logo(double size)
        {
            var c = new Canvas { Width = 40, Height = 40 };
            c.Children.Add(new Border { Width=40, Height=40, CornerRadius=new CornerRadius(11),
                Background=Fade("#D7C6FF","#9476F4",65) });
            c.Children.Add(Shape("M7,14 L20,7 33,14 20,21 Z",null,Ink("#271C47")));
            c.Children.Add(Shape("M8,20 L20,26.4 32,20 M8,25.8 L20,32.2 32,25.8",Ink("#372765"),null,2.7));
            return Fit(c,size);
        }

        public static FrameworkElement Mark(string family, double size)
        {
            var c = new Canvas { Width=24, Height=24 };
            switch (family)
            {
                case "codex":
                    for (int i=0; i<6; i++)
                    {
                        var ring = Shape("M11.9,8.1 L17.3,11.2 V16.8 C17.3,22.9 9.2,24.1 7.3,18.7",Ink("#E3E7EF"),null,1.55);
                        ring.RenderTransform = new RotateTransform(60*i,12,12);
                        c.Children.Add(ring);
                    }
                    break;
                case "gemini":
                    var gem = Fade("#EF7EAB","#5784F6",62);
                    gem.GradientStops.Add(new GradientStop(Ink("#A983FF").Color,0.42));
                    c.Children.Add(Shape("M12,0 C13.6,7.8 16.2,10.4 24,12 C16.2,13.6 13.6,16.2 12,24 C10.4,16.2 7.8,13.6 0,12 C7.8,10.4 10.4,7.8 12,0 Z",null,gem));
                    break;
                case "antigravity":
                    c.Children.Add(Shape("M2,20 C6,17 7,4 12,4 C17,4 18,17 22,20",Fade("#239DFE","#FEB745",310),null,3.8));
                    break;
                case "claude":
                    for (int i=0; i<13; i++)
                    {
                        var dash = Shape("M10.9,12 L11.3,"+(i%3==0?"2.5":"0.8")+" 13.4,1 L13.1,12 Z",null,Ink("#F3926D"));
                        dash.RenderTransform = new RotateTransform(i*360.0/13,12,12);
                        c.Children.Add(dash);
                    }
                    break;
                case "fx": return Icon("fx",size,"#70D8D6");
                case "kiro": return Icon("kiro",size,"#B296FA");
                case "pi": return Icon("pi",size,"#ABC9FF");
                default: return Icon("models",size,"#C5B0F8");
            }
            return Fit(c,size);
        }
        public static FrameworkElement Badge(string family, double size)
        {
            string bg = family=="claude" ? "#382922" : family=="gemini" ? "#282747" : "#292C35";
            return new Border { Background=Ink(bg), Width=size, Height=size, CornerRadius=new CornerRadius(size*.28),
                VerticalAlignment=VerticalAlignment.Center, Child=Mark(family,size*.65) };
        }
    }
}

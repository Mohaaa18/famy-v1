using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using VectorPath = System.Windows.Shapes.Path;

namespace Famy {
    static class Ui {
        public static Brush Tone(string key) {return (Brush)Application.Current.Resources[key];}
        public static Brush Color(string hex) {
            var brush=new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));brush.Freeze();return brush;
        }
        public static TextBlock Text(string text,double size=14,bool strong=false,string tone="Text") {
            return new TextBlock {Text=text,FontSize=size,FontWeight=strong?FontWeights.SemiBold:FontWeights.Normal,
                Foreground=Tone(tone),TextWrapping=TextWrapping.Wrap,LineHeight=Math.Ceiling(size*1.35)};
        }
        static readonly Dictionary<string,string> Paths=new Dictionary<string,string> {
            {"camera","M2,6 H6 L8,3 H14 L16,6 H20 V18 H2 Z M14,12 A3,3 0 1 1 8,12 A3,3 0 1 1 14,12"},
            {"folder","M2,6 V17 H20 V7 H11 L9,4 H2 Z"},
            {"back","M17,11 H5 M10,6 L5,11 10,16"},
            {"next","M4,11 H17 M12,6 L17,11 12,16"},
            {"print","M6,8 V3 H16 V8 M6,16 H3 V8 H19 V16 H16 M6,13 H16 V20 H6 Z M15,10 H17"},
            {"save","M11,3 V14 M7,10 L11,14 15,10 M3,15 V19 H19 V15"},
            {"repeat","M18,4 V9 H13 M18,9 A7,7 0 1 0 17,16"},
            {"close","M5,5 L17,17 M17,5 L5,17"},
            {"min","M5,11 H17"},
            {"max","M5,5 H17 V17 H5 Z"},
            {"shield","M11,2 L18,5 V11 Q18,15 11,20 Q4,15 4,11 V5 Z M8,11 L10,13 14,9"}
        };
        public static VectorPath Icon(string name,double size=18) {
            return new VectorPath {Data=Geometry.Parse(Paths[name]),Width=size,Height=size,Stroke=Tone("Text"),
                StrokeThickness=1.5,StrokeLineJoin=PenLineJoin.Round,StrokeStartLineCap=PenLineCap.Round,
                StrokeEndLineCap=PenLineCap.Round,Stretch=Stretch.Uniform,VerticalAlignment=VerticalAlignment.Center};
        }
        public static Button Button(string label,Action onClick,string icon=null,bool primary=false,bool alignLeft=false) {
            var text=Text(label,14,true);
            var button=new Button {HorizontalContentAlignment=alignLeft?HorizontalAlignment.Left:HorizontalAlignment.Center,
                Background=Tone(primary?"Accent":"Surface"),BorderBrush=Tone(primary?"Accent":"Border")};
            AutomationProperties.SetName(button,label);
            if(icon==null)button.Content=text;
            else {
                var content=new DockPanel {LastChildFill=true};
                var glyph=Icon(icon,16);glyph.Margin=new Thickness(0,0,9,0);
                DockPanel.SetDock(glyph,Dock.Left);
                content.Children.Add(glyph);content.Children.Add(text);button.Content=content;
            }
            button.Click+=(s,e)=>onClick();
            return button;
        }
        public static Button Symbol(string label,string icon,Action click) {
            var button=Button(label,click);button.Content=Icon(icon,13);button.MinHeight=36;button.Width=42;
            button.Padding=new Thickness(5);button.ToolTip=label;return button;
        }
        public static TextBox Input(string value="") {return new TextBox {Text=value,MaxLength=16000};}
        public static ComboBox Select(IEnumerable<object> choices,object selected=null) {
            var box=new ComboBox {MaxDropDownHeight=300};
            foreach(var value in choices)box.Items.Add(value);
            box.SelectedItem=selected;
            if(box.SelectedIndex<0&&box.Items.Count>0)box.SelectedIndex=0;
            return box;
        }
        public static CheckBox Check(string label,bool value=false) {
            var check=new CheckBox {IsChecked=value,Content=Text(label,14)};
            AutomationProperties.SetName(check,label);
            return check;
        }
        public static Border Card(UIElement child,double padding=18) {
            return new Border {Child=child,Padding=new Thickness(padding),CornerRadius=new CornerRadius(11),
                Background=Tone("Surface"),BorderBrush=Tone("Border"),BorderThickness=new Thickness(1)};
        }
        public static ScrollViewer Scroll(UIElement child) {
            return new ScrollViewer {Content=child,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,PanningMode=PanningMode.VerticalOnly};
        }
        public static StackPanel Stack(params FrameworkElement[] children) {
            var stack=new StackPanel();
            foreach(var child in children) {child.Margin=new Thickness(0,0,0,10);stack.Children.Add(child);}
            return stack;
        }
        public static WrapPanel Row(params FrameworkElement[] children) {
            var row=new WrapPanel();
            foreach(var child in children){child.Margin=new Thickness(0,0,8,7);row.Children.Add(child);}
            return row;
        }
        public static FrameworkElement Field(string label,FrameworkElement child) {
            AutomationProperties.SetName(child,label);
            return Stack(Text(label,13,true),child);
        }
        public static BitmapSource Decode(byte[] bytes,int width=0) {
            using(var memory=new MemoryStream(bytes,false)){
                var bitmap=new BitmapImage();
                bitmap.BeginInit();bitmap.CacheOption=BitmapCacheOption.OnLoad;bitmap.StreamSource=memory;
                if(width>0) {
                    using(var header=new MemoryStream(bytes,false))
                    using(var size=System.Drawing.Image.FromStream(header)) {
                        if(size.Width>=size.Height&&size.Width>width)bitmap.DecodePixelWidth=width;
                        else if(size.Height>width)bitmap.DecodePixelHeight=width;
                    }
                }
                bitmap.EndInit();bitmap.Freeze();return bitmap;
            }
        }
        public static BitmapSource ImageFile(string file,int width=720) {
            Local.CheckFolder(Path.GetDirectoryName(file));
            if((File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0)throw new IOException();
            return Decode(Pictures.Load(file).Bytes,width);
        }
        public static Image Image(BitmapSource source,Stretch stretch=Stretch.Uniform) {
            var image=new Image {Source=source,Stretch=stretch,SnapsToDevicePixels=true};
            RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.HighQuality);return image;
        }
        public static Window Dialog(Window owner,string title,FrameworkElement content,double width=540,double height=440) {
            var dialog=new Window {Owner=owner,Title=title,Width=width,Height=Math.Min(height,owner.ActualHeight),
                WindowStartupLocation=WindowStartupLocation.CenterOwner,ShowInTaskbar=false,ResizeMode=ResizeMode.NoResize,
                WindowStyle=WindowStyle.None,Background=Tone("Background"),Foreground=Tone("Text"),
                FontFamily=(FontFamily)Application.Current.Resources["UiFont"],UseLayoutRounding=true};
            var booth=owner as Booth;
            if(booth!=null)booth.WatchActivity(dialog);
            dialog.MaxWidth=Math.Max(320,owner.ActualWidth);
            var area=new DockPanel {Margin=new Thickness(19)};
            var top=new DockPanel {Margin=new Thickness(0,0,0,13)};
            var close=Symbol(L.Get("Fermer"),"close",()=>dialog.DialogResult=false);DockPanel.SetDock(close,Dock.Right);
            top.Children.Add(close);top.Children.Add(Text(title,22,true));
            DockPanel.SetDock(top,Dock.Top);area.Children.Add(top);area.Children.Add(content is StackPanel?(UIElement)Scroll(content):content);
            var frame=Card(area,0);frame.BorderBrush=Tone("Focus");frame.Background=Tone("Background");
            dialog.Content=frame;
            dialog.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape){dialog.Close();e.Handled=true;}};
            return dialog;
        }
        public static bool Confirm(Window owner,string title,string explanation,string action){
            var contents=Stack(Text(explanation,15));
            var dialog=Dialog(owner,title,contents,540,230);
            contents.Children.Add(Row(Button(action,()=>dialog.DialogResult=true,null,true),Button(L.Get("Annuler"),()=>dialog.DialogResult=false)));
            return dialog.ShowDialog()==true;
        }
        public static void Chrome(Window window) {
            WindowChrome.SetWindowChrome(window,new WindowChrome {CaptionHeight=0,ResizeBorderThickness=new Thickness(7),
                GlassFrameThickness=new Thickness(0),CornerRadius=new CornerRadius(0),UseAeroCaptionButtons=false});
        }
    }

    sealed class Comparison : FrameworkElement {
        readonly BitmapSource before,after;
        double split=.50;
        public Comparison(BitmapSource before,BitmapSource after) {
            this.before=before;this.after=after;Focusable=true;Cursor=Cursors.ScrollWE;
            AutomationProperties.SetName(this,L.Get("Comparer avant et après. Utilisez les flèches ou faites glisser le séparateur."));
            RenderOptions.SetBitmapScalingMode(this,BitmapScalingMode.HighQuality);
        }
        void Set(double value){split=Math.Max(.01,Math.Min(.99,value));InvalidateVisual();}
        protected override void OnMouseDown(MouseButtonEventArgs e){Focus();CaptureMouse();Set(e.GetPosition(this).X/ActualWidth);e.Handled=true;}
        protected override void OnMouseMove(MouseEventArgs e){if(IsMouseCaptured)Set(e.GetPosition(this).X/ActualWidth);}
        protected override void OnMouseUp(MouseButtonEventArgs e){if(IsMouseCaptured)ReleaseMouseCapture();}
        protected override void OnKeyDown(KeyEventArgs e){
            if(e.Key==Key.Left||e.Key==Key.Right){Set(split+(e.Key==Key.Left?-.04:.04));e.Handled=true;}
        }
        void Draw(DrawingContext dc,BitmapSource bitmap) {
            double scale=Math.Min(ActualWidth/bitmap.PixelWidth,ActualHeight/bitmap.PixelHeight);
            double w=bitmap.PixelWidth*scale,h=bitmap.PixelHeight*scale;
            dc.DrawImage(bitmap,new Rect((ActualWidth-w)/2,(ActualHeight-h)/2,w,h));
        }
        protected override void OnRender(DrawingContext dc) {
            var frame=new Rect(0,0,ActualWidth,ActualHeight);
            dc.PushClip(new RectangleGeometry(frame,10,10));dc.DrawRectangle(Ui.Tone("Background"),null,frame);
            Draw(dc,after);
            double x=ActualWidth*split;
            dc.PushClip(new RectangleGeometry(new Rect(0,0,x,ActualHeight)));
            dc.DrawRectangle(Ui.Tone("Background"),null,frame);Draw(dc,before);dc.Pop();
            var pen=new Pen(Ui.Tone("Text"),1.5);
            dc.DrawLine(pen,new Point(x,0),new Point(x,ActualHeight));
            dc.DrawEllipse(Ui.Tone("Background"),pen,new Point(x,ActualHeight/2),17,17);
            double y=ActualHeight/2;
            dc.DrawLine(pen,new Point(x-7,y),new Point(x+7,y));
            dc.DrawLine(pen,new Point(x-7,y),new Point(x-3,y-4));
            dc.DrawLine(pen,new Point(x-7,y),new Point(x-3,y+4));
            dc.DrawLine(pen,new Point(x+7,y),new Point(x+3,y-4));
            dc.DrawLine(pen,new Point(x+7,y),new Point(x+3,y+4));
            dc.Pop();
        }
    }
}

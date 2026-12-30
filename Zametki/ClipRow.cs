using System.Windows.Documents;
namespace Zametki;

// Track arranges the thumb from its viewport ratio, ignoring Thumb.MinHeight.
// Adjust only the track's ratio, leaving the real scroll range and page size intact.
internal sealed class HistoryViewport:System.Windows.Data.IMultiValueConverter
{
    public object Convert(object[] values,Type targetType,object parameter,CultureInfo culture)
    {
        if(values is not [double height,double range,double viewport]||height<=0)return 0d;
        double min=Math.Min(52,height/2);
        return Math.Max(viewport,range*min/(height-min));
    }
    public object[] ConvertBack(object value,Type[] types,object parameter,CultureInfo culture)=>throw new NotSupportedException();
}

internal sealed class ClipRow:StackPanel
{
    ClipWindow? Owner=>Window.GetWindow(this) as ClipWindow;
    public ClipRow(){Loaded+=(_,_)=>Draw();DataContextChanged+=(_,_)=>{if(IsLoaded)Draw();};}
    void Draw()
    {
        Children.Clear();
        if(DataContext is not Fragment c||Owner is not {} w)return;
        var p=w.P;
        var group=w.Group(c);
        if(ItemsControl.ContainerFromElement(w.List,this) is ListBoxItem li){
            int y=group!=""?26:0;
            if(li.Template.FindName("card",li) is Border card)card.Margin=new(0,y,0,0);
            if(li.Template.FindName("marker",li) is Border mark)mark.Margin=new(0,y+9,0,9);
        }
        if(group!=""){
            var title=ClipWindow.Text(group,12,"Mute");title.FontWeight=FontWeights.SemiBold;title.Margin=new(10,6,0,3);Children.Add(title);
        }
        var row=new DockPanel{Margin=new(6,p.Gap,6,p.Gap)};
        Children.Add(row);
        void Add(FrameworkElement el,Dock side=Dock.Left){DockPanel.SetDock(el,side);row.Children.Add(el);}
        var number=ClipWindow.Text(c.Position.ToString(),12,"Mute");
        number.MinWidth=28;number.TextWrapping=TextWrapping.NoWrap;number.TextAlignment=TextAlignment.Right;
        number.Typography.NumeralAlignment=FontNumeralAlignment.Tabular;
        var key=c.Position is >=1 and <=9?w.KeyName("cb"+c.Position):"";
        number.ToolTip="Позиция в списке · "+c.Position+(key==""?"":"\nВставить · "+key);
        Add(number);
        var tile=new Border{Width=p.Thumb,Height=p.Thumb,CornerRadius=new(7),Margin=new(6,0,11,0),VerticalAlignment=VerticalAlignment.Center};
        tile.SetResourceReference(BackgroundProperty,"Chip");
        if(c.Asset!=""){
            var img=new Image{Stretch=Stretch.UniformToFill,Clip=new RectangleGeometry(new Rect(0,0,p.Thumb,p.Thumb),7,7)};
            tile.Child=img;w.LoadThumbnail(img,c);
        }else if(Fragment.ColorValue(c.Text,out var color))tile.Background=new SolidColorBrush(color);
        else{var glyph=ClipWindow.Text(ClipWindow.Glyph(c.Kind),16,"Accent",true);glyph.HorizontalAlignment=HorizontalAlignment.Center;tile.Child=glyph;}
        tile.MouseLeftButtonUp+=(_,e)=>{e.Handled=true;w.OpenPreview(c);};tile.ToolTip="Предпросмотр";tile.Cursor=Cursors.Hand;Add(tile);
        var more=w.Icon("\uE712","Действия",()=>w.RowMenu(c,this));more.Width=26;more.Margin=new(2,0,0,0);more.VerticalAlignment=VerticalAlignment.Center;Add(more,Dock.Right);
        if(p.Time){var t=ClipWindow.Text(Fragment.Date(c.Last).ToString("HH:mm"),12,"Mute");t.Margin=new(7,0,4,0);Add(t,Dock.Right);}
        foreach(var icon in new[]{c.Star?"\uE735":"",c.Pin?"\uE840":""})if(icon!=""){var mark=ClipWindow.Text(icon,13,"Accent",true);mark.Margin=new(5,0,1,0);Add(mark,Dock.Right);}
        var info=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
        string excerpt=c.Label;
        var terms=ClipStore.Terms(w.Search.Text).SelectMany(t=>new[]{t,ClipStore.Flip(t)}).ToArray();
        if(terms.Length>0){
            string? found=new[]{excerpt,c.Text,c.Ocr,c.Comment,c.Tags,c.Source}.FirstOrDefault(t=>terms.Any(a=>Fragment.Norm(t).Contains(a)));
            if(found!=null)excerpt=found;
        }
        var norm=Fragment.Norm(excerpt);
        int hit=terms.Select(a=>norm.IndexOf(a,StringComparison.Ordinal)).Where(i=>i>=0).DefaultIfEmpty().Min();
        int start=Math.Max(0,hit-26);
        string shown=(start>0?"…":"")+excerpt.Substring(start,Math.Min(640,excerpt.Length-start)).Replace("\r","").Replace('\n',' ').Replace("\t","   ");
        var body=ClipWindow.Text("",14.5);body.TextTrimming=TextTrimming.CharacterEllipsis;body.LineHeight=20;body.MaxHeight=20*p.Lines+1;
        if(p.Lines==1)body.TextWrapping=TextWrapping.NoWrap;
        if(c.Kind=="Код")body.FontFamily=new("Cascadia Mono, Consolas");
        int pos=0;string flat=Fragment.Norm(shown);
        while(pos<shown.Length){
            var best=terms.Select(t=>(t,index:flat.IndexOf(t,pos,StringComparison.Ordinal))).Where(x=>x.index>=0).OrderBy(x=>x.index).FirstOrDefault();
            if(best.t==null){body.Inlines.Add(shown[pos..]);break;}
            body.Inlines.Add(shown[pos..best.index]);pos=best.index+best.t.Length;
            body.Inlines.Add(new Run(shown[best.index..pos]){Foreground=(Brush)w.FindResource("HitInk"),Background=(Brush)w.FindResource("HitFill")});
        }
        info.Children.Add(body);
        var meta=string.Join("   ·   ",new[]{p.Source?c.Source:"",c.Kind=="Текст"?"":c.Kind,c.Tags,c.Copies>1?"×"+c.Copies:""}.Where(s=>s!=""));
        if(meta!=""){var t=ClipWindow.Text(meta,12,"Mute");t.TextWrapping=TextWrapping.NoWrap;t.TextTrimming=TextTrimming.CharacterEllipsis;t.Margin=new(0,2,0,0);info.Children.Add(t);}
        Add(info);
    }
}

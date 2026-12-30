namespace Zametki;

public partial class MainWindow
{
    // Capture the actual WPF client visual in an isolated QA process.
    async Task Gallery()
    {
        string target=Environment.GetEnvironmentVariable("ZAMETKI_SCREENS")!;
        Directory.CreateDirectory(target);
        async Task Shot(string name,double scale=1){
            await writes.Drain();await Task.Delay(260);await Frame();
            var bmp=new RenderTargetBitmap((int)(Surface.ActualWidth*scale),(int)(Surface.ActualHeight*scale),96*scale,96*scale,PixelFormats.Pbgra32);
            bmp.Render(Surface);
            File.WriteAllBytes(Path.Combine(target,name+".png"),Png(bmp));
        }
        Width=660;Height=466;
        Log("system glass="+glass+" motion="+motion+" depth="+depth);
        await Shot("empty");
        DateTime day=DateTime.Today;
        Entry E(string body,int hour,int min,string title="",string folder="",string tags="",bool pin=false,bool star=false){
            long t=day.AddHours(hour).AddMinutes(min).ToUniversalTime().Ticks;
            return new Entry{Body=body,Title=title,Folder=folder,Tags=tags,Created=t,Edited=t,Note=title!="",Pin=pin,Star=star};
        }
        var drawing=new DrawingVisual();
        using(var dc=drawing.RenderOpen()){
            dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(52,90,158),Color.FromRgb(243,182,154),90),null,new Rect(0,0,500,300));
            dc.DrawEllipse(Brushes.PapayaWhip,null,new Point(350,110),41,41);
            dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(86,95,141)),null,Geometry.Parse("M0,150 L95,70 L246,146 L291,115 L419,161 L500,109 L500,300 L0,300Z"));
            dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(42,53,93)),null,Geometry.Parse("M0,125 L230,224 L381,151 L500,201 L500,300 L0,300Z"));
            dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(24,30,58)),null,Geometry.Parse("M0,210 L150,164 L346,246 L500,212 L500,300 L0,300Z"));
        }
        var img=new RenderTargetBitmap(500,300,96,96,PixelFormats.Pbgra32);img.Render(drawing);img.Freeze();
        const string id="15161718192021222324252627282930";
        var story=E("Встречаемся в субботу в 07:30 у главного входа на вокзал. Электричка до станции Дивногорск отправляется в 08:05.\r\n\r\nПервый день\r\n\r\nОт станции идём вдоль Енисея до смотровой площадки. На развилке у старого моста держимся правее. До места примерно полтора часа.\r\n\r\nВ рюкзак\r\n\r\n•  Термос и бутерброды\r\n•  Ветровка и перчатки\r\n•  Камера, запасной аккумулятор и карта памяти\r\n\r\nОбратная электричка в 18:40. Билеты уже в телефоне.",10,18,"Выходные в Дивногорске","Поездки","маршрут фото",true,true);
        var all=new[]{E("В пятницу забрать книгу из библиотеки",11,42),
            E("![Снимок](asset:"+id+")\r\nПалитра для обложки путеводителя",11,26),
            E("Уточнить, с какой платформы уходит электричка",10,53),
            E("Заказать запасной аккумулятор для камеры",9,36),
            E("https://example.org/routes/"+new string('a',180),9,15),
            E("Купить фильтры для кофе",-3,45),
            story,E("Мягкий свет на набережной сразу после рассвета. Проверить время восхода.",9,43,"Идеи для фотопрогулки","Фотография","фото"),
            E("Первая электричка в город идёт в 06:20. От дома до станции пешком 12 минут.",8,8,"Расписание на зиму","Поездки","маршрут"),
            E("Прочитать до конца месяца. Начать с рассказов о северных городах.",-4,17,"Книжная полка","Личное","книги"),
            E("Завершить отбор снимков. Подготовить подписи к разворотам.",-6,32,"План на декабрь","Личное","фото"),
            E(string.Concat(Enumerable.Repeat("Через перевал идём вдоль кромки леса. До поляны ещё два километра.\r\n",450))+"На карте точка «Сосна».", -27,18,"Путевой дневник","Поездки","маршрут")};
        await writes.Enqueue(()=>{db.AddAsset(id,Png(img));db.Batch(all);});
        Refresh();Quick.Focus();await Shot("quick");
        await Shot("quick-150",1.5);await Shot("quick-200",2);
        // Model the enabled OS setting in this process only. The WPF overlay is real,
        // the three surfaces under it are test brushes, not a DWM screenshot.
        foreach (var light in new[]{false,true}){
            pref.Theme=light?"Светлая":"Тёмная";
            RenderDesign(true);
            await Task.Delay(275);await Frame();
            Log("test glass requested, DWM attribute accepted="+glass);
            if(!glass)continue;
            var samples=new RenderTargetBitmap(660,466*3,96,96,PixelFormats.Pbgra32);
            var swatches=new DrawingVisual();
            using(var ctx=swatches.RenderOpen()){
                var color=new LinearGradientBrush{StartPoint=new Point(0,.1),EndPoint=new Point(.35,.8),SpreadMethod=GradientSpreadMethod.Reflect};
                color.GradientStops.Add(new GradientStop(Colors.DarkViolet,0));
                color.GradientStops.Add(new GradientStop(Colors.LightSkyBlue,.32));
                color.GradientStops.Add(new GradientStop(Colors.Crimson,.65));
                color.GradientStops.Add(new GradientStop(Colors.Gold,1));
                var shell=new VisualBrush(Surface);
                var paints=new Brush[]{Brushes.White,Brushes.Black,color};
                for(int i=0;i<3;i++){
                    var rect=new Rect(0,i*466,660,466);
                    ctx.DrawRectangle(paints[i],null,rect);
                    ctx.DrawRectangle(shell,null,rect);
                }
            }
            samples.Render(swatches);
            File.WriteAllBytes(Path.Combine(target,light?"glass-light.png":"glass-dark.png"),Png(samples));
        }
        pref.Theme="Тёмная";ApplyDesign();
        ShowSearch();Query.Text="электричка";await Shot("search");
        Query.Text="неизвестныйгород12345";await Shot("no-results");
        HideSearch();Navigate("notes");Width=1170;Height=756;await Shot("library");
        Width=716;await Shot("narrow");Width=530;await Shot("small");Width=1170;
        pref.Theme="Светлая";ApplyDesign();await Shot("light-library");
        ChangeMode(false);await Shot("light");
        pref.Glass=pref.Motion=pref.Depth=false;pref.Theme="Тёмная";ApplyDesign();await Shot("solid");
        Width=492;Height=370;await Shot("small-quick");
        Width=660;Height=466;
        pref.Motion=true;pref.Depth=true;pref.Glass=true;ApplyDesign();
        Insert(Quick,img);Quick.SelectedText="Проверка вложения";Quick.CaretIndex=Quick.Text.Length;await Shot("attachment");
        Quick.Select(0,0);
        var savedDraft=Quick.Text;
        ShowSearch();Query.Text="электричка";await Task.Delay(260);
        void Route(Key key) => Query.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,HwndSource.FromHwnd(hwnd)!,Environment.TickCount,key){RoutedEvent=Keyboard.PreviewKeyDownEvent});
        Expect(Results.SelectedIndex==0&&Results.Items.Count==3,"initial search selection");
        Route(Key.Down);Route(Key.Up);Route(Key.Down);
        await Shot("selected");
        Expect(Results.SelectedIndex==1&&Query.IsKeyboardFocused&&Results.SelectedItems.Count==1,"Down Up Down interrupted selection without stealing focus");
        var selectedRow=(ListBoxItem)Results.ItemContainerGenerator.ContainerFromIndex(1);
        var line=(Border)selectedRow.Template.FindName("marker",selectedRow);
        var card=(Border)selectedRow.Template.FindName("card",selectedRow);
        Expect(line.Background==FindResource("Accent")&&card.Background==FindResource("Active"),"active row fill and marker");
        Route(Key.Escape);
        Expect(!searching&&Quick.IsKeyboardFocused&&Quick.Text==savedDraft&&Quick.SelectionStart==0,"Esc to image draft");
        OpenRow(new Row(all[^1]));await Shot("long");
        if(motion){
            LinkPage();
            await Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ContextIdle);
            for(int i=0;i<8&&Math.Abs(edgeY.Y)<1;i++)await Frame();
            Log("marker position in transition "+edgeY.Y);
            var visual=new RenderTargetBitmap((int)Surface.ActualWidth,(int)Surface.ActualHeight,96,96,PixelFormats.Pbgra32);
            visual.Render(Surface);File.WriteAllBytes(Path.Combine(target,"transition.png"),Png(visual));
            await Task.Delay(260);await Frame();
            Expect(Math.Abs(edgeY.Y)<.01,"document marker settled");
        }
        Expect(Rows.SelectedItems.Count==1&&((Row)Rows.SelectedItem).Item!.Id==edit!.Id,"one selected row on document switch");
        Width=720;await Shot("narrow-150",1.5);Width=540;await Shot("narrow-200",2);
        Width=1170;
        _=Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,async ()=>{
            if(OwnedWindows.OfType<Window>().FirstOrDefault(w=>w.Title=="Настройки") is {} dialog){
                await Task.Delay(220);
                var body=(FrameworkElement)VisualTreeHelper.GetChild(dialog,0);
                var visual=new RenderTargetBitmap((int)body.ActualWidth,(int)body.ActualHeight,96,96,PixelFormats.Pbgra32);
                visual.Render(body);File.WriteAllBytes(Path.Combine(target,"settings.png"),Png(visual));dialog.Close();
            }
        });
        Settings();
        Log("screens complete");
    }
}

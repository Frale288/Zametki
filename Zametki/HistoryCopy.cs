namespace Zametki;

// Only explicit history commands use Copy/CopyText. The preparatory write for a paste
// and clearing the Windows clipboard never enter the copy completion branch.
internal enum ClipTransfer { Copy, CopyText, Paste, PasteText, Clear }

internal partial class ClipWindow
{
    bool suspended;
    IInputElement? suspendedFocus;
    bool copyBusy;
    TextBox? transformBody;
    Func<Task>? copyBatch;

    internal void SuspendToTray()
    {
        if(!IsVisible)return;
        if(layer=="gate"){Leave(false);return;}
        Invocation++;RememberSize();Notes.EndCapture();
        suspendedFocus=FocusManager.GetFocusedElement(this);
        pendingCommand=null;pendingSelection=0;searchToken?.Cancel();fetching=loading=false;
        suspended=true;
        Hide();Notice.Visibility=Collapsed;service.Locked=P.Hello;
        P.LastSection=P.Remember?section:"История";P.LastQuery=P.Remember?Search.Text:"";
        service.Save();
    }
    async void ResumeFromTray()
    {
        var call=Invocation;
        if(service.Locked){
            // The content, including an unsaved edit, remains covered during verification.
            ShellGrid.Visibility=Hidden;
            Place();Show();Activate();Native.SetForegroundWindow(handle);
            bool ok=await DeviceFeatures.Verify(handle);
            if(call!=Invocation||!IsVisible)return;
            if(!ok){Hide();Notes.Notify("История заблокирована. Подтвердите вход при следующем открытии.");return;}
            service.Locked=false;
        }
        suspended=false;
        if(items.Any(x=>x.Due!=0&&x.Due<=Fragment.Now))Purge();
        ShellGrid.Visibility=Visible;
        Place();Show();Place();Activate();Native.SetForegroundWindow(handle);
        if(layer==""){Search.Focus();Keyboard.Focus(Search);Reload(true);}
        else if(suspendedFocus is UIElement {IsVisible:true,IsEnabled:true} field)Keyboard.Focus(field);
        suspendedFocus=null;UpdateKeys();Appear();
    }
    void EnableHistorySelection(TextBox field)
    {
        // WPF routes keyboard and built-in context-menu Copy through the same command.
        // Search, preferences and the ordinary notes editor are deliberately not registered.
        CommandManager.AddPreviewExecutedHandler(field,(_,e)=>{
            if(e.Command!=ApplicationCommands.Copy)return;
            e.Handled=true;
            CopyTextFromHistory(field.SelectedText);
        });
    }
    async void CopyTextFromHistory(string value)
    {
        if(copyBusy||busy||!IsVisible||service.Locked||P.Private)return;
        copyBusy=true;
        try{await service.Send(new(){Text=value},ClipTransfer.CopyText,target);}
        catch(Exception ex){service.Fail(ex);}
        finally{copyBusy=false;}
    }
    async Task CopyParts(Fragment[] parts,string separator)
    {
        if(parts.Length==0||parts.Any(x=>x.Due>0&&x.Due<=Fragment.Now)){
            Message("Один из фрагментов уже недоступен. Повторите выбор.");return;
        }
        var call=Invocation;
        var combined=parts.Length==1?parts[0]:await Task.Run(()=>CombineForClipboard(parts,separator));
        if(!IsVisible||call!=Invocation)return;
        await service.Send(combined,ClipTransfer.Copy,target);
    }
    static Fragment CombineForClipboard(Fragment[] parts,string separator)
    {
        var result=new Fragment{
            Text=string.Join(separator,parts.Select(x=>x.Plain).Where(x=>x.Length>0)),
            Due=parts.Where(x=>x.Due>0).Select(x=>x.Due).DefaultIfEmpty().Min()
        };
        var paths=parts.SelectMany(x=>x.Paths??Array.Empty<string>()).ToArray();
        if(paths.Length>0)result.Paths=paths;
        var png=parts.Where(x=>x.Image!=null).Select(x=>x.Image!).ToArray();
        if(png.Length==1)result.Image=png[0];
        if(png.Length>1){
            // Windows has a single bitmap slot. Preserve all selected images at native resolution.
            var decoded=png.Select(x=>ClipNative.Decode(x)).ToArray();
            int width=decoded.Max(x=>x.PixelWidth),height=decoded.Sum(x=>x.PixelHeight);
            var strip=new WriteableBitmap(width,height,96,96,PixelFormats.Bgra32,null);
            int y=0;
            foreach(var src in decoded){
                var img=new FormatConvertedBitmap(src,PixelFormats.Bgra32,null,0);
                int stride=checked(img.PixelWidth*4);
                byte[] row=new byte[checked(stride*img.PixelHeight)];
                img.CopyPixels(row,stride,0);
                strip.WritePixels(new Int32Rect(0,y,img.PixelWidth,img.PixelHeight),row,stride,0);y+=img.PixelHeight;
            }
            using var stream=new MemoryStream();
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(strip));encoder.Save(stream);
            result.Image=stream.ToArray();
        }
        return result;
    }
    bool HandleCopyKey(KeyEventArgs e,string chord,string? command)
    {
        if(service.Locked||P.Private||layer is not ("" or "preview" or "edit" or "queue"))return false;
        bool standard=command is "cbCopyAlt" or "cbCopyInsert";
        if(!standard&&command!="cbCopy")return false;
        if(Keyboard.FocusedElement is TextBox box){
            if(standard&&(box.SelectionLength>0||!box.IsReadOnly&&box!=Search))return false;
            if(box!=Search&&layer is not ("edit" or "preview")&&!box.IsReadOnly)return false;
        }
        e.Handled=true;
        if(e.IsRepeat||busy||copyBusy)return true;
        if(layer=="edit"&&transformBody!=null)CopyTextFromHistory(transformBody.Text);
        else if(layer=="queue"&&copyBatch!=null)_=copyBatch();
        else if(loading)pendingCommand="cbCopy";
        else Execute("cbCopy");
        return true;
    }
}

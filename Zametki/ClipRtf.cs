namespace Zametki;

// Treat RTF as data. Never load a document control, OLE object, font, resource or hyperlink.
internal static class ClipRtf
{
    readonly record struct Style(int Page=1252,int Fallback=1,bool Hidden=false,bool Bold=false,bool Italic=false);
    static ClipRtf()=>Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    static Encoding EncodingOf(int page)
    {
        try{return Encoding.GetEncoding(page);}catch{return Encoding.Latin1;}
    }
    internal static string Text(byte[] bytes,bool markdown=false)
    {
        var src=Encoding.Latin1.GetString(bytes);
        var output=new StringBuilder();var stack=new Stack<Style>();
        var s=new Style(1252,1);int skip=0;
        var pending=new List<byte>();bool b=false,i=false;
        void Emit(string value){
            if(s.Hidden||value.Length==0)return;
            if(markdown){
                if(i&&(!s.Italic||s.Bold!=b)){output.Append('_');i=false;}
                if(b!=s.Bold){output.Append("**");b=s.Bold;}
                if(i!=s.Italic){output.Append('_');i=s.Italic;}
            }
            output.Append(value);
        }
        void Flush(){
            if(pending.Count==0)return;
            Emit(EncodingOf(s.Page).GetString(pending.ToArray()));pending.Clear();
        }
        void Byte(byte val){if(skip>0){skip--;return;}if(!s.Hidden)pending.Add(val);}
        for(int p=0;p<src.Length;){
            char c=src[p++];
            if(c is '\r' or '\n')continue;
            if(c=='{'){Flush();stack.Push(s);skip=0;continue;}
            if(c=='}'){Flush();if(stack.TryPop(out var outer))s=outer;skip=0;continue;}
            if(c!='\\'||p>=src.Length){Byte((byte)c);continue;}
            char next=src[p++];
            if(next is '\\' or '{' or '}'){Byte((byte)next);continue;}
            if(next=='\''&&p+2<=src.Length&&byte.TryParse(src.AsSpan(p,2),NumberStyles.HexNumber,CultureInfo.InvariantCulture,out byte code)){Byte(code);p+=2;continue;}
            Flush();
            if(next=='*'){s=s with{Hidden=true};continue;}
            if(next=='~'){Byte(32);continue;}
            if(!char.IsAsciiLetter(next))continue;
            int word=p-1;while(p<src.Length&&char.IsAsciiLetter(src[p]))p++;
            string name=src[word..p];int arg=p;
            if(p<src.Length&&src[p]=='-')p++;
            while(p<src.Length&&char.IsAsciiDigit(src[p]))p++;
            if(!int.TryParse(src.AsSpan(arg,p-arg),out int n))n=1;
            if(p<src.Length&&src[p]==' ')p++;
            switch(name){
                case "bin":p+=(int)Math.Clamp((long)n,0,src.Length-p);break;
                case "fonttbl":case "colortbl":case "stylesheet":case "info":case "object":case "pict":case "filetbl":case "fldinst":case "header":case "footer":case "datastore":case "listtable":case "xmlopen":case "generator":s=s with{Hidden=true};break;
                case "ansicpg":s=s with{Page=n};break;
                case "uc":s=s with{Fallback=Math.Max(n,0)};break;
                case "u":Emit(((char)n).ToString());skip=s.Fallback;break;
                case "b":s=s with{Bold=n!=0};break;
                case "i":s=s with{Italic=n!=0};break;
                case "plain":s=s with{Bold=false,Italic=false};break;
                case "line":case "par":case "row":Emit("\r\n");break;
                case "tab":case "cell":Emit("\t");break;
                case "emdash":Emit("—");break;
                case "endash":Emit("–");break;
                case "bullet":Emit("•");break;
            }
        }
        Flush();if(i)output.Append('_');if(b)output.Append("**");
        return output.ToString().Trim();
    }
}
Add-Type -AssemblyName PresentationCore,PresentationFramework,WindowsBase
$svg = @'
<DrawingGroup xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
<GeometryDrawing Geometry="M58 6 L198 6 Q250 6 250 58 L250 198 Q250 250 198 250 L58 250 Q6 250 6 198 L6 58 Q6 6 58 6">
<GeometryDrawing.Brush><LinearGradientBrush StartPoint="0,0" EndPoint=".75,1"><GradientStop Color="#B5E5FF" Offset="0"/><GradientStop Color="#818FFA" Offset=".55"/><GradientStop Color="#715AD3" Offset="1"/></LinearGradientBrush></GeometryDrawing.Brush>
</GeometryDrawing>
<GeometryDrawing Brush="#774239A3" Geometry="M40 77 Q36 59 56 56 L147 39 Q164 36 168 54 L190 180 Q194 198 174 201 L84 218 Q66 221 62 202 Z"/>
<GeometryDrawing Brush="#F6FAFF" Geometry="M79 56 Q79 38 97 38 L193 38 Q211 38 211 56 L211 160 L160 212 L97 212 Q79 212 79 194 Z"/>
<GeometryDrawing Brush="#BEC2FF" Geometry="M160 212 L160 176 Q160 160 176 160 L211 160 Z"/>
<GeometryDrawing Brush="#7369DF" Geometry="M105 82 Q105 75 112 75 L177 75 Q184 75 184 82 Q184 89 177 89 L112 89 Q105 89 105 82 M105 115 Q105 108 112 108 L159 108 Q166 108 166 115 Q166 122 159 122 L112 122 Q105 122 105 115"/>
</DrawingGroup>
'@
$group=[Windows.Markup.XamlReader]::Parse($svg)
$writer=[IO.BinaryWriter]::new([IO.File]::Create((Join-Path $PSScriptRoot '..\Zametki\mark.ico')))
$sizes=16,24,32,48,64,128,256
$writer.Write([int16]0)
$writer.Write([int16]1)
$writer.Write([int16]$sizes.Length)
$offset=6+16*$sizes.Length
$data=@()
foreach ($size in $sizes){
 $drawing=[Windows.Media.DrawingVisual]::new()
 $ctx=$drawing.RenderOpen()
 $ctx.PushTransform([Windows.Media.ScaleTransform]::new($size/256,$size/256))
 $ctx.DrawDrawing($group)
 $ctx.Close()
 $bitmap=[Windows.Media.Imaging.RenderTargetBitmap]::new($size,$size,96,96,[Windows.Media.PixelFormats]::Pbgra32)
 $bitmap.Render($drawing)
 $encoder=[Windows.Media.Imaging.PngBitmapEncoder]::new()
 $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
 $stream=[IO.MemoryStream]::new()
 $encoder.Save($stream)
 $data+=,($stream.ToArray())
 $writer.Write([byte]($size%256))
 $writer.Write([byte]($size%256))
 $writer.Write([int16]0)
 $writer.Write([int16]1)
 $writer.Write([int16]32)
 $writer.Write([int]$stream.Length)
 $writer.Write([int]$offset)
 $offset+=$stream.Length
}
foreach($entry in $data){$writer.Write([byte[]]$entry)}
$writer.Close()

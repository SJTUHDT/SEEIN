using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Media3D;

namespace Seein.WallpaperPreview;
internal sealed class WallpaperColorEffect:ShaderEffect
{
    public static readonly DependencyProperty InputProperty=RegisterPixelShaderSamplerProperty(nameof(Input),typeof(WallpaperColorEffect),0);
    public Brush Input{get=>(Brush)GetValue(InputProperty);set=>SetValue(InputProperty,value);}
    private static DependencyProperty Constant(string name,int register)=>DependencyProperty.Register(name,typeof(Point3D),typeof(WallpaperColorEffect),new UIPropertyMetadata(new Point3D(),PixelShaderConstantCallback(register)));
    public static readonly DependencyProperty Row0Property=Constant("Row0",0),Row1Property=Constant("Row1",1),Row2Property=Constant("Row2",2),BiasProperty=Constant("Bias",3);
    internal WallpaperColorEffect(WallpaperOptions options)
    {
        PixelShader=new PixelShader{UriSource=new Uri(Path.Combine(AppContext.BaseDirectory,"seewall-color.ps"))};
        double[,] matrix={{1,0,0},{0,1,0},{0,0,1}};
        void Mix(double[,] next){var result=new double[3,3];for(var y=0;y<3;y++)for(var x=0;x<3;x++)for(var k=0;k<3;k++)result[y,x]+=next[y,k]*matrix[k,x];matrix=result;}
        void Saturate(double amount){double[] l={.2126,.7152,.0722};var next=new double[3,3];for(var y=0;y<3;y++)for(var x=0;x<3;x++)next[y,x]=l[x]*(1-amount)+(x==y?amount:0);Mix(next);}
        void Hue(double angle){var c=Math.Cos(angle*Math.PI/180);var s=Math.Sin(angle*Math.PI/180);Mix(new double[,]{{.213+.787*c-.213*s,.715-.715*c-.715*s,.072-.072*c+.928*s},{.213-.213*c+.143*s,.715+.285*c+.140*s,.072-.072*c-.283*s},{.213-.213*c-.787*s,.715-.715*c+.715*s,.072+.928*c+.072*s}});}
        if(options.ColorEnabled){Saturate(options.Saturation/50);Hue((options.Hue-50)*3.6);}
        if(options.Filter=="grayscale")Saturate(0);
        if(options.Filter is "warm" or "cool"){
            var a=options.Filter=="warm"?.3:.15;Mix(new double[,]{{1-a+.393*a,.769*a,.189*a},{.349*a,1-a+.686*a,.168*a},{.272*a,.534*a,1-a+.131*a}});
            if(options.Filter=="cool")Hue(165);else Saturate(1.1);
        }
        var brightness=options.ColorEnabled?options.Brightness/50:1;var contrast=options.ColorEnabled?options.Contrast/50:1;var offset=.5*(1-contrast);
        for(var y=0;y<3;y++){var sum=0d;for(var x=0;x<3;x++)sum+=matrix[y,x];SetValue(y switch{0=>Row0Property,1=>Row1Property,_=>Row2Property},new Point3D(matrix[y,0]*brightness*contrast,matrix[y,1]*brightness*contrast,matrix[y,2]*brightness*contrast));if(y==0)SetValue(BiasProperty,new Point3D(sum*offset,0,0));else{var bias=(Point3D)GetValue(BiasProperty);if(y==1)bias.Y=sum*offset;else bias.Z=sum*offset;SetValue(BiasProperty,bias);}}
        foreach(var property in new[]{InputProperty,Row0Property,Row1Property,Row2Property,BiasProperty})UpdateShaderValue(property);
    }
}

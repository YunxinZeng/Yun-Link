// Local artwork from the matching Mirract catalog. See Apple/licenses/device-frames/SOURCE.md and
// the individual artwork licenses. AirPlay names are not hardware identifiers.
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Web.Script.Serialization;
using System.Text.RegularExpressions;

namespace DroidDesk {
// Public catalog fields are filled by JavaScriptSerializer.
#pragma warning disable 0649
internal class FrameBounds {
    public int frameWidth,frameHeight,screenX,screenY,screenWidth,screenHeight;
    public string id;
}
internal sealed class Finish:FrameBounds {
    public string assetId;
    // Picker swatches are visual labels only. Actual housing pixels come from the matching frame.
    static readonly Dictionary<string,string[]> labels=new Dictionary<string,string[]> {
        {"black",new[]{"黑色","#232429"}},
        {"black-titanium",new[]{"黑色钛金属","#464646"}},
        {"blue",new[]{"蓝色","#73A0D8"}},
        {"blue-titanium",new[]{"蓝色钛金属","#505970"}},
        {"burgundy",new[]{"勃艮第红","#82374B"}},
        {"cloud-white",new[]{"云白色","#F7F7F5"}},
        {"coral",new[]{"珊瑚色","#FA7963"}},
        {"cosmic-orange",new[]{"宇宙橙","#F38843"}},
        {"deep-blue",new[]{"深蓝色","#36415B"}},
        {"desert-titanium",new[]{"沙漠色钛金属","#BCA28B"}},
        {"glacier",new[]{"冰川色","#DAE8EE"}},
        {"gold",new[]{"金色","#D9B990"}},
        {"graphite",new[]{"石墨色","#535456"}},
        {"green",new[]{"绿色","#639788"}},
        {"jet-black",new[]{"亮黑色","#161619"}},
        {"lavender",new[]{"薰衣草紫","#B6B1DA"}},
        {"light-gold",new[]{"浅金色","#E7D4B4"}},
        {"matte-black",new[]{"磨砂黑色","#303135"}},
        {"midnight",new[]{"午夜色","#303A46"}},
        {"midnight-green",new[]{"暗夜绿色","#47554F"}},
        {"mist-blue",new[]{"雾蓝色","#C2D1E7"}},
        {"natural-titanium",new[]{"原色钛金属","#A29A8C"}},
        {"night-sky",new[]{"夜空色","#32394F"}},
        {"pacific-blue",new[]{"海蓝色","#32556A"}},
        {"pink",new[]{"粉色","#EBA8B5"}},
        {"purple",new[]{"紫色","#9F89BB"}},
        {"red",new[]{"红色","#CA3541"}},
        {"rose-gold",new[]{"玫瑰金色","#E4B2AA"}},
        {"sage",new[]{"鼠尾草绿","#A3B39F"}},
        {"sierra-blue",new[]{"远峰蓝色","#A5BED4"}},
        {"silver",new[]{"银色","#DADBDC"}},
        {"sky-blue",new[]{"天蓝色","#BDD7ED"}},
        {"soft-pink",new[]{"浅粉色","#F5D6DA"}},
        {"space-black",new[]{"深空黑色","#44454A"}},
        {"space-gray",new[]{"深空灰色","#737478"}},
        {"star-white",new[]{"星白色","#F7F5EE"}},
        {"starlight",new[]{"星光色","#ECE6D9"}},
        {"teal",new[]{"青绿色","#61AEAC"}},
        {"ultramarine",new[]{"群青色","#6666D2"}},
        {"white",new[]{"白色","#F1F1F1"}},
        {"white-titanium",new[]{"白色钛金属","#E4E1DD"}},
        {"yellow",new[]{"黄色","#F9E288"}},
    };
    public string Swatch=>id!=null&&labels.TryGetValue(id,out var c)?c[1]:"#CBD5E4";
    public string Label=>id!=null&&labels.TryGetValue(id,out var c)?c[0]:(id??"默认").Replace("-"," ");
    public override string ToString()=>Label;
}
internal sealed class FrameModel:FrameBounds {
    public string name,defaultColorId;
    public string[] productTypes;
    public Finish[] colors;
    public FrameModel[] displayModes;
    public override string ToString()=>name;
}
internal sealed class AppleFrame {
    sealed class Catalog {public int schema;public FrameModel[] frames;}
    #pragma warning restore 0649
    static string Folder=>Path.Combine(AppleCore.Folder,"Frames");
    static FrameModel[] catalog;
    static DateTime folderStamp,indexStamp;
    static readonly FrameModel[] empty=new FrameModel[0];
    public static FrameModel[] Models {
        get{
            // The Android overview can be drawn before optional artwork has
            // been staged. Never make that first empty lookup permanent.
            var index=Path.Combine(Folder,"apple-device-frames.json");
            try{
                if(!File.Exists(index))return empty;
                var folder=Directory.GetLastWriteTimeUtc(Folder);
                var stamp=File.GetLastWriteTimeUtc(index);
                if(catalog!=null&&folderStamp==folder&&indexStamp==stamp)return catalog;
                var data=new JavaScriptSerializer().Deserialize<Catalog>(File.ReadAllText(index));
                if(data?.schema!=1||data.frames==null)return empty;
                var available=data.frames.SelectMany(m=>new[]{m}.Concat(m.displayModes??empty)).Where(m=>Variants(m).Any())
                    .OrderBy(m=>m.name.StartsWith("iPhone")?0:1).ThenByDescending(m=>m.name).ToArray();
                if(available.Length==0)return empty;
                folderStamp=folder;indexStamp=stamp;
                return catalog=available;
            }catch(Exception){return empty;}
        }
    }
    static string ImagePath(string id,bool mask)=>Path.Combine(Folder,id+(mask?"-screen":"")+".png");
    public static Finish[] Variants(FrameModel model){
        if(model==null)return new Finish[0];
        var source=model.colors??new Finish[0];
        if(source.Length==0)source=new[]{new Finish{id=model.defaultColorId,assetId=model.id}};
        return source.Where(c=>Regex.IsMatch(c.assetId??"",@"\A[a-z0-9_-]+\z")&&File.Exists(ImagePath(c.assetId,false))&&File.Exists(ImagePath(c.assetId,true))).ToArray();
    }
    public static FrameModel Default(string product,bool tablet){
        var models=Models;
        return models.FirstOrDefault(m=>m.productTypes?.Contains(product)==true)
            ?? models.FirstOrDefault(m=>m.id==(tablet?"ipad-pro-13-inch-m4":"iphone-17-pro"))
            ?? models.FirstOrDefault(m=>m.id.StartsWith(tablet?"ipad":"iphone",StringComparison.Ordinal));
    }
    public readonly FrameBounds Bounds;
    public readonly BitmapSource Art,Mask;
    readonly byte[] maskPixels;
    static BitmapSource Decode(string path,PixelFormat format){
        using(var fs=File.OpenRead(path)){
            var frame=new PngBitmapDecoder(fs,BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.OnLoad).Frames[0];
            if(frame.PixelWidth>4096||frame.PixelHeight>4096)throw new InvalidDataException("边框资源尺寸异常");
            var converted=new FormatConvertedBitmap(frame,format,null,0);converted.Freeze();return converted;
        }
    }
    public AppleFrame(FrameModel model,Finish finish){
        Bounds=finish.frameWidth>0?(FrameBounds)finish:model;
        var b=Bounds;
        Art=Decode(ImagePath(finish.assetId,false),PixelFormats.Pbgra32);
        var mask=Decode(ImagePath(finish.assetId,true),PixelFormats.Gray8);
        if(Art.PixelWidth!=b.frameWidth||Art.PixelHeight!=b.frameHeight||mask.PixelWidth!=b.frameWidth||mask.PixelHeight!=b.frameHeight)
            throw new InvalidDataException("边框与屏幕蒙版的尺寸不匹配");
        var rect=new Int32Rect(b.screenX,b.screenY,b.screenWidth,b.screenHeight);
        maskPixels=new byte[rect.Width*rect.Height];
        mask.CopyPixels(rect,maskPixels,rect.Width,0);
        var pixels=new byte[maskPixels.Length*4];
        for(int i=0;i<maskPixels.Length;i++)pixels[4*i+3]=maskPixels[i];
        Mask=BitmapSource.Create(rect.Width,rect.Height,96,96,PixelFormats.Pbgra32,null,pixels,rect.Width*4);
        Mask.Freeze();
    }
    // Same inscribed safe rectangle used by the native Android projection.
    // Bounds are expressed in original artwork pixels.
    internal Thickness SafeEdges(){
        int w=Bounds.screenWidth,h=Bounds.screenHeight,center=(h/2)*w;
        int left=0,right=0,top=0,bottom=0;
        while(left<w&&maskPixels[center+left]<248)left++;
        while(right<w-left&&maskPixels[center+w-1-right]<248)right++;
        left+=2;right+=2;
        bool Clear(int y){
            for(int x=left;x<w-right;x++)if(maskPixels[y*w+x]<248)return false;
            return true;
        }
        for(int i=0;i<h/3;i++){
            if(!Clear(i))top=i+1;
            if(!Clear(h-i-1))bottom=i+1;
        }
        return new Thickness(left,top+2,right,bottom+2);
    }
    public bool ScreenContains(double x,double y){
        int u=(int)(x*Bounds.screenWidth),v=(int)(y*Bounds.screenHeight);
        return u>=0&&v>=0&&u<Bounds.screenWidth&&v<Bounds.screenHeight&&maskPixels[v*Bounds.screenWidth+u]>100;
    }
}
}

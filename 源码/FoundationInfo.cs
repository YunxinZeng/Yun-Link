// Offline XML fixture parser for protocol regression tests only.
using System;
using System.IO;
using System.Collections.Generic;
using System.Xml;
using System.Globalization;
namespace DroidDesk {
internal sealed class FoundationInfo {
    internal string Version, State, Formats, Features;
    internal uint Mask;
    internal static FoundationInfo Parse(Stream stream){
        var xml=new XmlDocument { XmlResolver=null };
        using(var reader=XmlReader.Create(stream,new XmlReaderSettings{
            DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=262144
        }))xml.Load(reader);
        var r=xml.DocumentElement;
        if (r==null||r.Name!="root"||r.GetAttribute("status_code")!="200"||r["uniqueid"]==null||
            !uint.TryParse(r["ServerCodecModeSupport"]?.InnerText,NumberStyles.None,CultureInfo.InvariantCulture,out uint mask))
            throw new InvalidDataException("无法识别主机能力");
        var version=r["SunshineVersion"]?.InnerText??r["appversion"]?.InnerText??"GameStream";
        if(version.Length>72||version.IndexOfAny(new[]{'\r','\n'})>=0)throw new InvalidDataException("版本字段无效");
        var codecs=new List<string>();
        // SCM flags from moonlight-common-c/src/Limelight.h, published by Foundation src/nvhttp.cpp.
        string[] names={"H.264","HEVC","HEVC 10-bit","AV1","AV1 10-bit","H.264 4:4:4","HEVC 4:4:4","HEVC 10-bit 4:4:4","AV1 4:4:4","AV1 10-bit 4:4:4"};
        uint[] bits={1,256,512,65536,131072,262144,524288,1048576,2097152,4194304};
        for(int n=0;n<bits.Length;n++)if((mask&bits[n])!=0)codecs.Add(names[n]);
        var caps=new List<string>();
        var features=(r["FsFeatures"]?.InnerText??"").Split(',');
        if(Array.IndexOf(features,"appfacts")>=0)caps.Add("应用详情");
        if(Array.IndexOf(features,"art")>=0)caps.Add("封面");
        if(Array.IndexOf(features,"poster_variants")>=0)caps.Add("多尺寸海报");
        if(Array.IndexOf(features,"bigscreen")>=0)caps.Add("大屏模式");
        if(int.TryParse(r["VddCapabilityVersion"]?.InnerText,out int vdd)&&vdd>0)caps.Add("虚拟显示接口 v"+vdd);
        var state=r["state"]?.InnerText;
        return new FoundationInfo {Version=version, Mask=mask, Formats=codecs.Count==0?"未报告已知编码":string.Join("、",codecs),
            Features=string.Join("、",caps), State=state=="SUNSHINE_SERVER_FREE"?"空闲":state=="SUNSHINE_SERVER_BUSY"?"使用中":"已响应"};
    }
    internal string Summary {get{return Version+"   ·   "+State+"\n主机声明    "+Formats+(Features.Length==0?"":"\n扩展接口    "+Features);}}
}
}

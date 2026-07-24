using System;
using System.IO;

public class SearchDll
{
    public static void Main()
    {
        byte[] data = File.ReadAllBytes(@"D:\CS\IndustrialEdgeGateway\Lib\Protocol.Core.dll");
        string content = System.Text.Encoding.UTF8.GetString(data);
        Console.WriteLine("StatusChangeReport: " + content.Contains("StatusChangeReport"));
        Console.WriteLine("ReplyStatusChangeReport: " + content.Contains("ReplyStatusChangeReport"));
        Console.WriteLine("StatusReq: " + content.Contains("StatusReq"));
    }
}

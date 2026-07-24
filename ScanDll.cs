using System;
using System.IO;
using System.Text;

public class ScanDll
{
    public static void Main()
    {
        byte[] data = File.ReadAllBytes(@"D:\CS\IndustrialEdgeGateway\Lib\Protocol.Core.dll");
        string ascii = Encoding.ASCII.GetString(data);
        string utf16 = Encoding.Unicode.GetString(data);
        
        Check(ascii, "StatusChangeReport");
        Check(utf16, "StatusChangeReport");
        Check(ascii, "StatusReq");
    }
    
    static void Check(string content, string search)
    {
        if (content.Contains(search))
            Console.WriteLine("Found: " + search);
        else
            Console.WriteLine("Not Found: " + search);
    }
}

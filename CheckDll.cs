using System;
using Protocol.Core.Enums;
using Protocol.Core.Messages;

public class CheckDll
{
    public static void Main()
    {
        Console.WriteLine("CommandType.StatusChangeReport exists: " + Enum.IsDefined(typeof(CommandType), "StatusChangeReport"));
        Console.WriteLine("StatusChangeReportMessage type: " + typeof(StatusChangeReportMessage).FullName);
        Console.WriteLine("ReplyStatusChangeReportMessage type: " + typeof(ReplyStatusChangeReportMessage).FullName);
    }
}

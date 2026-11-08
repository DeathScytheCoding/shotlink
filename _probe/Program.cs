using System.IO;

var t = Directory.CreateTempSubdirectory();
Console.WriteLine("OK: " + t.FullName);
try { Directory.Delete(t.FullName, true); Console.WriteLine("cleanup OK"); }
catch (Exception e) { Console.WriteLine("cleanup err: " + e.Message); }

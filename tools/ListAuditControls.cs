using System;using System.IO;using System.Linq;using System.Collections.Generic;using Mono.Cecil;
class ListAuditControls{
 static void Main(string[] args){using(var m=ModuleDefinition.ReadModule(args[0])){foreach(var t in m.Types){if(!(t.Namespace=="Veeam.EndPoint.Backup.UI"||t.Namespace=="Veeam.Backup.UI"))continue;if(!t.Name.EndsWith("Ctrl"))continue;var c=t.Methods.FirstOrDefault(x=>x.Name==".ctor"&&x.Parameters.Count==0&&x.HasBody);if(c==null)continue;var calls=c.Body.Instructions.Where(x=>x.OpCode.Code==Mono.Cecil.Cil.Code.Call||x.OpCode.Code==Mono.Cecil.Cil.Code.Callvirt).Select(x=>((MethodReference)x.Operand).Name).Where(x=>x!=".ctor"&&x!="InitializeComponent").Distinct();Console.WriteLine(t.FullName+" | "+string.Join(",",calls));}}}
}

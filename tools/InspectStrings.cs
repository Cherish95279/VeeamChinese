using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Web.Script.Serialization;
using Mono.Cecil;
using Mono.Cecil.Cil;
class InspectStrings {
 static IEnumerable<TypeDefinition> Types(IEnumerable<TypeDefinition> ts) { foreach(var t in ts) {yield return t; foreach(var n in Types(t.NestedTypes)) yield return n;} }
 static void Main(string[] args) {
  var rows = new List<object>();
  foreach(var file in Directory.GetFiles(args[0], "Veeam*.dll")) {
   try { using(var m=ModuleDefinition.ReadModule(file)) {
    foreach(var t in Types(m.Types)) foreach(var method in t.Methods) if(method.HasBody) {
     var ins=method.Body.Instructions;
     for(int i=0;i<ins.Count;i++) if(ins[i].OpCode.Code==Code.Ldstr) {
      string s=(string)ins[i].Operand;
      if(s.Length<1)continue;
      var next=string.Join(" | ",ins.Skip(i+1).Take(5).Select(x=>x.ToString()));
      rows.Add(new {file=Path.GetFileName(file),type=t.FullName,method=method.Name,offset=ins[i].Offset,value=s,next=next});
     }
    }
   }} catch(Exception ex) {Console.Error.WriteLine(file+": "+ex.Message);}
  }
  var json=new JavaScriptSerializer { MaxJsonLength=int.MaxValue };
  File.WriteAllText(args[1],json.Serialize(rows),System.Text.Encoding.UTF8);
  Console.WriteLine(rows.Count);
 }
}

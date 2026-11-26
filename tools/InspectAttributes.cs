using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Web.Script.Serialization;
using Mono.Cecil;
class InspectAttributes {
 static IEnumerable<TypeDefinition> Types(IEnumerable<TypeDefinition> ts){foreach(var t in ts){yield return t;foreach(var n in Types(t.NestedTypes))yield return n;}}
 static void Add(ICustomAttributeProvider p,HashSet<string> result){foreach(var a in p.CustomAttributes){if(!System.Text.RegularExpressions.Regex.IsMatch(a.AttributeType.Name,"Description|Display|Category|ToolTip|Caption|Prompt"))continue;foreach(var arg in a.ConstructorArguments)if(arg.Value is string)result.Add((string)arg.Value);foreach(var arg in a.Properties)if(arg.Argument.Value is string)result.Add((string)arg.Argument.Value);}}
 static void Main(string[] args){var result=new HashSet<string>();foreach(var file in Directory.GetFiles(args[0],"Veeam*.dll")){try{using(var m=ModuleDefinition.ReadModule(file)){foreach(var t in Types(m.Types)){Add(t,result);foreach(var f in t.Fields)Add(f,result);foreach(var p in t.Properties)Add(p,result);foreach(var method in t.Methods)Add(method,result);}}}catch{}}File.WriteAllText(args[1],new JavaScriptSerializer().Serialize(result.ToArray()),System.Text.Encoding.UTF8);Console.WriteLine("Display attribute strings="+result.Count);}
}

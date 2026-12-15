/*
*  Copyright (c) 2022-2026 MASES s.r.l.
*
*  Licensed under the Apache License, Version 2.0 (the "License");
*  you may not use this file except in compliance with the License.
*  You may obtain a copy of the License at
*
*  http://www.apache.org/licenses/LICENSE-2.0
*
*  Unless required by applicable law or agreed to in writing, software
*  distributed under the License is distributed on an "AS IS" BASIS,
*  WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
*  See the License for the specific language governing permissions and
*  limitations under the License.
*
*  Refer to LICENSE for more information.
*/

// #define DEBUG_PERFORMANCE

#nullable enable

using Avro.Specific;
using Avro;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using System.Reflection;
using System.Runtime.Loader;

namespace MASES.EntityFrameworkCore.KNet.Serialization.Avro;

public sealed class AvroGeneratedAssembly : IDisposable
{
    private readonly AssemblyLoadContext _context;

    internal AvroGeneratedAssembly(AssemblyLoadContext context, Assembly assembly)
    {
        _context = context;
        Assembly = assembly;
    }

    public Assembly Assembly { get; }

    // Generated Avro records (ISpecificRecord)
    public IEnumerable<Type> EntityTypes => Assembly.GetTypes().Where(t => typeof(ISpecificRecord).IsAssignableFrom(t));

    public void Dispose() => _context.Unload();
}

public static class AvroSchemaBuilder
{
    // --- migrated from KNet: output on disk ---------------------------------------

    public static void BuildSchemaClasses(string outputFolder, params string[] schemas)
    {
        var codeGen = CreateCodeGen(schemas);
        codeGen.WriteTypes(outputFolder, skipDirectories: true);
    }

    public static void BuildSchemaClassesFromFiles(string outputFolder, params string[] schemaFiles)
    {
        var codeGen = CreateCodeGen(schemaFiles.Select(File.ReadAllText));
        codeGen.WriteTypes(outputFolder, skipDirectories: true);
    }

    // --- Added: output in memory -----------------------------------------

    public static AvroGeneratedAssembly BuildSchemaAssembly(string assemblyName, params string[] schemas) => Compile(assemblyName, CreateCodeGen(schemas));

    public static AvroGeneratedAssembly BuildSchemaAssemblyFromFiles(string assemblyName, params string[] schemaFiles) => Compile(assemblyName, CreateCodeGen(schemaFiles.Select(File.ReadAllText)));

    // --- internals ------------------------------------------------------------

    private static CodeGen CreateCodeGen(IEnumerable<string> schemas)
    {
        var codeGen = new CodeGen();
        foreach (var schemaText in schemas)
        {
            codeGen.AddSchema(schemaText);
        }
        codeGen.GenerateCode();
        return codeGen;
    }

    private static AvroGeneratedAssembly Compile(string assemblyName, CodeGen codeGen)
    {
        var trees = codeGen.GetTypes().Values.Select(src => CSharpSyntaxTree.ParseText(src, new CSharpParseOptions(LanguageVersion.Latest)));

        var refs = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p))
            .Append(MetadataReference.CreateFromFile(typeof(Schema).Assembly.Location));

        var compilation = CSharpCompilation.Create(assemblyName, trees, refs, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        using var ms = new MemoryStream();
        var result = compilation.Emit(ms);
        if (!result.Success)
        {
            var errors = string.Join(Environment.NewLine, result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));
            throw new InvalidOperationException($"Avro generated code compilation failed:{Environment.NewLine}{errors}");
        }

        ms.Position = 0;
        var context = new AssemblyLoadContext(assemblyName, isCollectible: true);
        var assembly = context.LoadFromStream(ms);
        return new AvroGeneratedAssembly(context, assembly);
    }
}

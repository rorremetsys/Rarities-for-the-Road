using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace RoadMovie.Quality;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class GameCallbackSuppressor : DiagnosticSuppressor
{
    private static readonly SuppressionDescriptor Callback = new("RMQ0001", "IDE0051",
        "Harmony invokes patch callbacks and Verse invokes debug actions through reflection.");

    public override ImmutableArray<SuppressionDescriptor> SupportedSuppressions => [Callback];

    public override void ReportSuppressions(SuppressionAnalysisContext context)
    {
        foreach (var diagnostic in context.ReportedDiagnostics)
        {
            var location = diagnostic.Location;
            if (location.SourceTree is not { } tree) continue;
            var node = tree.GetRoot(context.CancellationToken).FindToken(location.SourceSpan.Start).Parent;
            if (node?.FirstAncestorOrSelf<MethodDeclarationSyntax>() is not { } declaration ||
                context.GetSemanticModel(tree).GetDeclaredSymbol(declaration, context.CancellationToken) is not IMethodSymbol { IsStatic: true } method)
                continue;
            if (HasAttribute(method, "LudeonTK.DebugActionAttribute") ||
                (method.Name is "Prefix" or "Postfix" or "Finalizer" or "Transpiler" or "Prepare" or "TargetMethod" or "TargetMethods" or "Cleanup" &&
                 HasAttribute(method.ContainingType, "HarmonyLib.HarmonyPatch")))
                context.ReportSuppression(Suppression.Create(Callback, diagnostic));
        }
    }

    private static bool HasAttribute(ISymbol symbol, string name) =>
        symbol.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == name);
}

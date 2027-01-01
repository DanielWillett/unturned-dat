using System;
using UnturnedDat.Data.Diagnostics;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Parsing;
using UnturnedDat.Data.Project;
using UnturnedDat.Data.Project.Semantics;
using UnturnedDat.Data.Spec;
using UnturnedDat.Data.Types;

namespace UnturnedDat.Data.CodeFixes;

internal class GenerateNewGuid : PerPropertyCodeFix<GenerateNewGuid.GenerateNewGuidState>
{
    private readonly IParsingServices _parsingServices;

    internal struct GenerateNewGuidState
    {
        public bool Dashes;
        public FileRange Range;
    }

    public override bool NeedsExplicitDiscover => false;

    protected override string GetLocalizedTitle(CodeFixInstance<GenerateNewGuidState> instance)
    {
        return DiagnosticResources.UNT107_CodeFix_Annotation_Label;
    }

    public GenerateNewGuid(
        ISemanticModelProvider modelProvider,
        IParsingServices parsingServices)
        : base(DatDiagnostics.UNT111, modelProvider, parsingServices)
    {
        _parsingServices = parsingServices;
        ValidTypes = [ GuidType.Instance ];
    }

    public override bool TryApplyToProperty(
        out GenerateNewGuidState state,
        out FileRange range,
        ref bool hasDiagnostic,
        IPropertySourceNode propertyNode,
        IType propertyType,
        DatProperty property,
        ref FileEvaluationContext ctx)
    {
        state = default;
        range = default;

        if (propertyNode.ValueKind == SourceValueType.Value)
        {
            string? valueStr = propertyNode.GetValueString(out _);
            state.Dashes = valueStr != null && Guid.TryParseExact(valueStr, "D", out _);
            state.Range = propertyNode.GetValueRange();
            return true;
        }

        return false;
    }

    public override void ApplyCodeFix(in CodeFixParameters<GenerateNewGuidState> parameters, IMutableWorkspaceFile file)
    {
        GenerateNewGuidState state = parameters.State;
        file.UpdateText(state, (updater, state) =>
        {
            const string annotation = "a";
            updater.AddAnnotation(annotation,
                DiagnosticResources.UNT107_CodeFix_Annotation_Label,
                DiagnosticResources.UNT107_CodeFix_Annotation_Desc,
                needsConfirmation: false
            );

            Guid guid;
            do
            {
                guid = Guid.NewGuid();
            }
            while (!_parsingServices.Installation.FindFile(guid).IsNull);

            updater.ReplaceText(state.Range, state.Dashes ? guid.ToString("D") : guid.ToString("N"), annotation);
        });
    }
}
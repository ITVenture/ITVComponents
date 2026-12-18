using System;
using System.Linq;
using ITVComponents.WebCoreToolkit.Blazor.SharedComponents;
using ITVComponents.WebCoreToolkit.ExtensionFields;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews.Test;

/// <summary>
/// The kinds of extension fields (toolkit core) and of declared form fields (Blazor.MudBlazor) are cast into each other:
/// names and numeric values must stay equal.
/// </summary>
[TestClass]
public class ExtensionFieldKindParityTest
{
    [TestMethod]
    public void FieldKindsMatch() => AssertSame<ExtensionFieldKind, DeclaredFieldKind>();

    [TestMethod]
    public void PatternSyntaxesMatch() => AssertSame<ExtensionFieldPatternSyntax, DeclaredFieldPatternSyntax>();

    private static void AssertSame<TCore, TForm>() where TCore : struct, Enum where TForm : struct, Enum
    {
        var core = Enum.GetValues<TCore>().Select(n => (Name: n.ToString(), Value: Convert.ToInt32(n))).ToArray();
        var form = Enum.GetValues<TForm>().Select(n => (Name: n.ToString(), Value: Convert.ToInt32(n))).ToArray();
        CollectionAssert.AreEqual(form, core, $"{typeof(TCore).Name} and {typeof(TForm).Name} differ");
    }
}

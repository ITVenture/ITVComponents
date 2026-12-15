# BUG PRE304: Script-Funktionen lassen sich nicht mehr an Delegate-Parameter übergeben

**Status:** behoben (2026-12-15) · **Datum:** 2026-12-15 · **Quelle:** Testprogramm der CPS-Scripts gegen `ITVComponents.SimpleReporting.PdfSharp` 5.0.0-PRE304 (`cpsscripts\PdfSharpTest`)

## Symptom

Jeder Aufruf einer .NET-Methode, die einen Delegate-Parameter erwartet und dem das Script eine Script-Funktion
übergibt, scheitert mit:

```
ITVComponents.Scripting.CScript.Exceptions.ScriptException: No capable Method found for DrawRecordset
   at ITVComponents.Scripting.CScript.Runtime.InterpretedFunction.Run(ExecutionContext context)
   ...
```

Ein Beispiel ist das Muster aller CPS-RenderScripts:

```javascript
Pdf.DrawRecordset(RenderRequest.DetailData, null, DrawDetailRecord, null);
// BaseDocumentPrinter.DrawRecordset(DynamicResult[], Action<RenderContext,bool>, Action<DynamicResult,int,RenderContext>, Action<RenderContext,bool>)
```

Unter Legacy4.x (ScriptVisitor) funktioniert derselbe Aufruf. Betroffen ist also der neue Interpreter.

## Ursache

`ITVComponents.Scripting.CScript/Core/Methods/MethodHelper.cs`, `EqualSignatures`, Z. 645–646:

```csharp
retVal &= ((parameterTypes[i] == typeof(ObjectLiteral) && parameters[a].ParameterType.IsInterface) ||
           (parameterTypes[i] == typeof(FunctionLiteral) && typeof(Delegate).IsAssignableFrom(parameters[a].ParameterType)) ||
           ...
```

Der Vergleich prüft den **exakten** Typ. Im neuen Interpreter sind Script-Funktionen aber `InterpretedFunction`
(`Interpreter/Runtime/InterpretedFunction.cs`). Das ist eine Unterklasse des jetzt abstrakten `FunctionLiteral`.
`parameterTypes[i]` ist `typeof(InterpretedFunction)`, deshalb greift die Bedingung nie.

Auch die Ausweichroute führt zu nichts: `MakeCapableMethodArguments` geht ohne params-Array auf `TryWidenArguments`. Dort ist
`Action<…>.IsInstanceOfType(InterpretedFunction)` false, und `IsWideningConversion` lehnt ab.

Die Umwandlung *nach* der Auswahl (`GetCapableMethod`, Z. ~199–205) prüft bereits richtig mit `oargs[i] is FunctionLiteral`.
Auch der params-Zweig (Z. ~412–424) arbeitet mit `is`. Nur die Signaturprüfung vergleicht exakt.

## Vorschlag

```csharp
retVal &= ((parameterTypes[i] != null && typeof(ObjectLiteral).IsAssignableFrom(parameterTypes[i]) && parameters[a].ParameterType.IsInterface) ||
           (parameterTypes[i] != null && typeof(FunctionLiteral).IsAssignableFrom(parameterTypes[i]) && typeof(Delegate).IsAssignableFrom(parameters[a].ParameterType)) ||
           ...
```

Für `ObjectLiteral` gibt es heute keine Unterklasse. Die Änderung macht den Vergleich aber robust für den Fall, dass
später eine dazukommt. `NativeScriptHelper.cs`, Z. 418 (`type == typeof(ObjectLiteral)`) sollte bei der Gelegenheit
ebenfalls geprüft werden.

## Test

Im `ITVComponents.Scripting.CScript.Test` ein Script, das eine Script-Funktion an eine .NET-Methode übergibt:
- mit `Action<T>`, `Action<T1,T2>` und `Func<T,TResult>`,
- mit einem `null`-Argument neben der Funktion, wie bei `DrawRecordset(data, null, fx, null)`,
- mit einer Script-Funktion, die weniger Parameter deklariert, als der Delegate hat, wie bei
  `DrawListHead(renderContext)` für `Action<RenderContext,bool>` in RenderScript3/4.

Als Gegenprobe läuft `cpsscripts\PdfSharpTest\Net10` (`--repeat 3`). Danach müssen RenderScript3/4/8 und ReportRenderScript1
PDFs erzeugen.

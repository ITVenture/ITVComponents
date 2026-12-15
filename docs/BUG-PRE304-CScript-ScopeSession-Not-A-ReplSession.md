# BUG PRE304: `ScriptFile.Execute(variables, …)` übergibt eine Sitzung, die `ExpressionParser` nicht kennt (`$$` scheitert)

**Status:** behoben (2026-12-15) · **Datum:** 2026-12-15 · **Quelle:** Testprogramm der CPS-Scripts gegen ITVComponents 5.0.0-PRE304 (`cpsscripts\PdfSharpTest`)

## Symptom

Ein Script wird mit Variablen gestartet. Ruft es dann `$$` (Formatting) mit einem Ausdruck auf, der eine
Script-Variable verwendet, scheitert der Aufruf:

```csharp
ScriptFile<IRequestDocumentRenderScript>.FromFile(path)
    .Execute(variables, a => DefaultCallbacks.PrepareDefaultCallbacks(a.Scope, a.ReplSession));
```

```javascript
obj = { ...,
    Render: function(){ remarks = $$(@"Manufactured i.a.w. [obj.RenderRequest.RequestData.TargetSpecification] ..."); ... } };
return obj;
```

```
ScriptException: Member obj is not declared on ITVComponents.Scripting.CScript.ScriptFile`1+ScopeSession[...]
   at ...Helpers.MemberAccessHelper.GetMemberValue(...)
   at ...Core.RuntimeSafety.Scope.GetValue(String name, Boolean rootOnly)
   ...
   at ...Core.ExpressionParser.Parse(String expression, IDisposable replSession)
   at ITVComponents.Formatting.Parser.Model.FormattableString.BindElement(...)
   at ITVComponents.Formatting.ScriptExtensions.ScriptExtensionHelper.ScriptFormat(IDisposable context, String format)
```

Unter Legacy4.x läuft derselbe Aufruf. CPS nutzt für die RenderScripts den Weg über `ExpressionParser.BeginRepl` +
`Execute(session)` und ist deshalb nicht betroffen. Betroffen ist jeder Aufrufer, der `Execute(IDictionary, …)` verwendet.

## Ursache

- `ScriptFile.Execute(IDictionary<string,object>, InitializeScopeVariables, ScriptingPolicy)` baut einen `Scope` auf.
  `Prepare` reicht den Callbacks dann als `ReplSession` die private Klasse `ScriptFile<T>.ScopeSession` weiter
  (der Fixture `session`).
- `ExpressionParser.Parse(string, IDisposable replSession)` erkennt nur `InterpreterBuffer.ReplSession`. Alles andere
  fällt auf `Parse(expression, replSession, null)` zurück und wird dort als **Objekt** behandelt. Der Scope wird also aus
  den Membern von `ScopeSession` gebildet, nicht aus `ScopeSession.Scope`.
- Mit derselben Sitzung wirft `ScriptFile.Execute(IDisposable session)` sogar ausdrücklich
  (`"Interpreter session expected!"`). Ein verschachteltes `RunScript`/`RunFromStream` (DefaultCallbacks) aus einem so
  gestarteten Script scheitert demnach ebenfalls. Das ist aus dem Code abgeleitet und nicht reproduziert.

## Vorschlag

Beide Sitzungsarten über eine gemeinsame (interne) Schnittstelle erkennen, z.B. `IScopedSession { IScope Scope; ScriptingPolicy Policy; }`,
die `InterpreterBuffer.ReplSession` und `ScopeSession` beide implementieren. Dann `ExpressionParser.Parse`/`ParseBlock`
und `ScriptFile.Execute(IDisposable)` darauf prüfen. Alternativ erzeugt `Execute(IDictionary, …)` direkt eine
`InterpreterBuffer.ReplSession` statt einer `ScopeSession`.

## Test

Im `ITVComponents.Scripting.CScript.Test` (mit Verweis auf Formatting) über `Execute(variables, prepare)` ein Script
ausführen, das in einer Funktion `$$("[obj.Value]")` auf eine eigene Top-Level-Variable `obj` auflöst. Zusätzlich
ein verschachteltes `RunScript` aus einem solchen Script heraus.

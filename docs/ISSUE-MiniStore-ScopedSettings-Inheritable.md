# ISSUE: `IScopedSettings`/`IScopedSettingsProvider` können keine vererbbare Mandanten-Einstellung schreiben

**Status:** umgesetzt (geerbte Einstellungen lesen, `NotInheritable`, Verschlüsselungs-Schlüssel, Cache) · **Datum:** 2026-12-02 · **Version:** 5.0.0-PRE287 ·
**Quelle:** MiniStore, Felddefinition für den Kundenstamm (`docs/Plan-Kunden-und-Kalender.md` dort, §3.3)

## Worum es geht

MiniStore legt eine Mandanten-Einstellung (`CustomerFieldsDefinition`) an der Wurzel einer Kette an. Alle
Filialen darunter sollen sie lesen, bis eine Filiale eine eigene anlegt. Der Baum-Provider liest genau so: Er
läuft `UpwardsTenantTree` nach `ParentLevel` aufsteigend durch und nimmt die erste Zeile.

Lesen geht also. **Schreiben über die Toolkit-API erzeugt aber eine Zeile, die nie vererbt wird.**

## Der Fall

`TreeShared/Settings/TenantSettingsProvider.cs`:

| Stelle | Was geschieht |
|---|---|
| `:77–80` (`GetJsonSetting`) | `where … && (t.ParentLevel == 1 \|\| s.Inheritable)`: Von einem Vorfahren gilt eine Zeile nur mit `Inheritable = true`. |
| `:222–231` (`UpdateJsonSetting`) | Eine **neue** Zeile entsteht mit `JsonSetting`, `SettingsKey`, `TenantId` und ohne `Inheritable`. Die Spalte ist `bool NOT NULL`, also steht dort `false`. |
| `IScopedSettings<T>.Update(...)` | Alle vier Überladungen gehen darüber und kennen keinen Parameter dafür. |

Folge: Eine Einstellung, die eine Anwendung über `IScopedSettings<T>.Update` an einem Eltern-Mandanten
setzt, sieht **kein** Kind. Das Fehlerbild meldet nichts. Das Kind liest `null` bzw. den Vorgabewert, als
gäbe es die Einstellung nicht. Setzen lässt sich `Inheritable` heute nur in der Admin-Maske der
Mandanten-Einstellungen (ADM) oder über eine Mandanten-Vorlage
(`HierarchyTenantSettingTemplateMarkup.Inheritable`).

Dasselbe gilt sinngemäss für `UpdateLiteralSetting`.

## Vorschlag

```csharp
// IScopedSettings<TSettings>
void Update(TSettings newValue, bool useTenantEncryption, bool? inheritable);
void Update(string explicitSettingName, TSettings newValue, bool useTenantEncryption, bool? inheritable);

// IScopedSettingsProvider
void UpdateJsonSetting(string key, string explicitUserScope, string value, bool? inheritable);
void UpdateLiteralSetting(string key, string explicitUserScope, string value, bool? inheritable);
```

- `inheritable = null` lässt den Wert einer **bestehenden** Zeile unverändert und setzt bei einer neuen die
  Vorgabe. Damit ändern die bestehenden Überladungen ihr Verhalten nicht. Ob die Vorgabe `false` bleibt
  oder einstellbar wird, entscheidet das Toolkit.
- Im flachen Betrieb wird der Parameter ignoriert. Dort gibt es keine Vererbung.

## Eine verwandte Frage, ungeprüft

`GetJsonSetting(key, explicitUserScope)` (`:169–181`) liest über `UpwardsTenantTreeView` mit dem
Mandanten aus dem Parameter. Die Sicht hat aber einen globalen Filter auf den **aktuellen** Mandanten
(`GlobalFilterBuilder.ConfigureUpwardsTree`: `u.OutermostLeafTenantName.ToLower() == CurrentTenant`).
Steht der Benutzer in Mandant A und fragt nach Mandant B, schliessen sich beide Bedingungen vermutlich aus,
und das Ergebnis ist leer.

MiniStore braucht genau das: Die Feldliste eines Kunden richtet sich nach dem Mandanten, **dem der Kunde
gehört**, nicht nach dem aktuellen. Falls der Verdacht stimmt, wäre ein `IgnoreQueryFilters()` (bzw. ein
erhöhter Sichtbereich) an dieser Stelle die Lösung. Die Berechtigung, Mandant B überhaupt anzufragen,
prüft dann der Aufrufer.

## Umsetzung

**Abgrenzung:** Einstellungen übergeordneter Mandanten lassen sich lesen, aber nicht schreiben. `Update` schreibt
immer für den aktuellen Mandanten. Fremde Mandanten (Geschwister, andere Bäume) werden nie gelesen.

**Der Befund oben trifft nicht zu, ein anderer schon.**
- `HierarchyTenantSetting.Inheritable` hat im Modell die Vorgabe `= true`. Eine über `Update` neu angelegte Zeile
  war also immer vererbbar. Die Zeile `:222–231` in der Tabelle oben ist falsch.
- Das Lesen hat die Vererbung verhindert. Der Provider liest auf einem frischen Kontext mit
  `IncludeParentTree = false`, und dann reduzieren zwei globale Filter alles auf den eigenen Mandanten: Die Sicht
  `UpwardsTenantView` liefert nur die eigene Zeile (`GlobalFilterBuilder.cs:141`), `TenantSettings` nur die
  Zeilen des eigenen Mandanten (`:77`). Eine Einstellung beim Vorfahren fehlte still, ob vererbbar oder nicht.
  Betroffen war jeder Benutzer mit aktivem Mandantenfilter, ausser bei `ShowAllTenants`.

**Behoben:**
- `TreeShared/Settings/TenantSettingsProvider` hebt beim Lesen (alle vier `Get…Setting`) die Sicht auf die eigene
  Kette hinauf an: `securityAccessProvider.CreateForCaller(ctx, new TTrustConfig { IncludeParentTree = true,
  ShowAllTenants = false, HideGlobals = false })`, wie `DbPluginsSelector` für vererbbare Plugins. Neue
  Konstruktor-Abhängigkeit `ISecurityAccessProvider`.
- Ein expliziter Scope, der den aktuellen Mandanten nennt, liest ebenfalls die Kette hinauf. Einer, der einen
  **anderen** Mandanten nennt, liefert weiterhin nichts. Das ist gewollt.
- Neues Enum `SettingInheritance { Default, NotInheritable }` (`ITVComponents.WebCoreToolkit.Configuration`) als
  optionaler Parameter an allen vier `IScopedSettings<T>.Update`-Überladungen und an
  `IScopedSettingsProvider.UpdateJsonSetting`/`UpdateLiteralSetting`. Er wirkt **nur beim Anlegen**: `Default`
  belässt die Modell-Vorgabe (vererbbar), `NotInheritable` beschränkt die Zeile auf den eigenen Mandanten. Eine
  bestehende Zeile behält ihre Markierung. Der flache Provider ignoriert ihn. Bewusst kein `bool`: Neben
  `bool useTenantEncryption` hätte `Update(value, true)` doppeldeutig gewirkt.
- MiniStore: `settings.Update(definition)` an der Wurzel der Kette genügt.
- Tests: `TenantSettingsTreeTest` (TenantSecurity.Test) für Erben über zwei Ebenen, nicht vererbbar, nächste Zeile
  gewinnt, Literal, expliziter Scope, keine Geschwister/Kinder, Schreiben mit und ohne `NotInheritable`, bestehende
  Zeile behält ihre Markierung.

**Mitbehoben in `ScopedSettingsImpl`:**
- `useTenantEncryption` wurde nicht beachtet. Es galt immer der Mandantenschlüssel, und ohne Mandantenschlüssel
  brach der Aufruf ab (`EncryptJsonObjectForScope`). Der Parameter wählt den **Schlüssel**: `true` = Mandant,
  `false` = global (`JsonHelper.EncryptJsonValues(value, (byte[])null)`). BREAKING für Aufrufer, die `false`
  übergeben und mit dem Mandantenschlüssel entschlüsseln (`Migration_4.x-5.x.md` §9).
- Die Überladungen mit `explicitSettingName` haben den Cache nicht geleert. War der explizite Name gleich dem
  Typnamen, lieferte `Value` danach den alten Wert. Alle vier gehen jetzt über eine gemeinsame `Write`-Methode, die
  den Cache immer leert.

**Lesen mit fremdem Mandanten:** Wird es nicht geben, das ist eine bewusste Entscheidung. Die Feldliste
eines Kunden kommt aus der Kette des aktuellen Mandanten.

## Umgehung

Nicht mehr nötig. Ein direktes Schreiben im `ApplicationDbContext` kann entfallen.

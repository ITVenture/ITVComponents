# ISSUE: Onboarding ohne Konto – der Laden entsteht erst auf „Meine Mandanten“, der Benutzer kommt dort nicht hin

**Status:** behoben (Leitfaden §141, ab 5.0.0-PRE292) · **Datum:** 2026-12-07 · **Version:** 5.0.0-PRE291 ·
**Quelle:** MiniStore, Registrierung eines neuen Ladens über `/Account/Onboarding/Start`

## Worum es geht

Wer sich ohne bestehendes Konto anmeldet, landet mit seinen Angaben in `PendingOnboardings` (Status `Pending`). Den
Mandanten legt erst `CompletePendingOnboardingAsync` an (`OnboardingPendingHelper.CompleteAsync`), und das ruft
ausschliesslich `MyTenants.razor` bzw. `MyTenantsSettings` auf.

Auf diese Seite führt aber nur das automatische Anmelden im **selben** Browser (`TryJoinAutoLoginAsync`, Join-Nonce-Cookie,
der wartende Tab lädt nach). In allen anderen Fällen kommt der Benutzer nicht dorthin:

- Er öffnet den Bestätigungslink in einem anderen Browser oder im Mailprogramm. Dann gibt es kein Nonce-Cookie.
- `ConfirmEmail.razor` zeigt danach nur „Thank you for confirming your email.“. Den Rückweg, den `Start.razor` dem
  Mailer mitgibt (`SendConfirmationAsync(..., "/Account/Onboarding/MyTenants")`), wertet die Seite nicht aus und
  bietet keinen Link weiter.
- Der Benutzer meldet sich über `/Account/Login` ohne `returnUrl` an und landet auf `/`.

## Fehlerbild

Auf `/` hat der Benutzer keinen Mandanten. Im Log steht nur:

```
No eligible scopes for user labels [n.britschgi@gmx.ch]. The user cannot switch to any tenant; only tenant-neutral pages remain reachable.
No tenant could be resolved, so the access check for [n.britschgi@gmx.ch] was never performed and returns false …
```

Die Meldungen zeigen auf Rechte und Mandanten. Die eigentliche Ursache ist eine offene Zeile in `PendingOnboardings`
(`Status = 1`, `CreatedTenantId = NULL`), und dazu gibt es keine Meldung. Der Benutzer sieht eine leere Startseite und
wartet, bis er zufällig „Meine Mandanten“ öffnet.

## Vorschlag

In dieser Reihenfolge, die ersten beiden genügen wohl:

1. **Nach der Anmeldung prüfen.** Hat der Benutzer eine offene `PendingOnboarding`, führt die Anmeldung (bzw. die
   Auflösung des Mandanten nach der Anmeldung) nach `/Account/Onboarding/MyTenants`, unabhängig vom `returnUrl`. Damit
   ist jeder Weg abgedeckt: anderer Browser, Anmeldung Tage später, Lesezeichen.
2. **`ConfirmEmail.razor` nimmt den Rückweg auf**, den der Mailer schon kennt: einen Knopf „Weiter“ bzw. „Anmelden“
   mit `returnUrl=/Account/Onboarding/MyTenants` (über `LocalReturnUrl.Sanitize`), statt nur „Danke“.
3. **Eine Meldung im Log**, wenn ein Benutzer ohne wählbaren Mandanten eine offene Anmeldung hat
   („pending onboarding for … not completed yet; it completes on /Account/Onboarding/MyTenants“). Das würde die
   irreführende Spur über „No eligible scopes“ auflösen.

## Umgehung in MiniStore

`Home.razor` prüft beim Aufbau über einen eigenen Dienst (`PendingOnboardingCheck`: `UserManager.GetUserAsync` →
`PendingOnboardings` mit `Status == Pending` und derselben Mailadresse) und leitet dann nach
`Account/Onboarding/MyTenants` weiter. Das deckt nur die Startseite ab und fällt weg, sobald das Toolkit es selbst
erledigt.

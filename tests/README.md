# Tests

Dieser Bereich enthält Integrationstests für den Identity-Service und das Gateway.
Die Identity-Tests prüfen die Registrierung gegen eine eigene lokale
SQL-Server-LocalDB-Testdatenbank. Die Gateway-Tests verwenden einen lokalen
Testserver als Identity-Ziel und prüfen die Weiterleitung.
Ein erfolgreicher Build ersetzt die Testausführung nicht.

Neue Tests nach dem verantwortlichen Service ordnen:

```text
tests/
  Gateway/
    RevolutReplica.Gateway.IntegrationTests/
  Clients/
    RevolutReplica.Client.UnitTests/
  Services/
    Accounts/
      RevolutReplica.Accounts.UnitTests/
      RevolutReplica.Accounts.IntegrationTests/
    Identity/
      RevolutReplica.Identity.UnitTests/
      RevolutReplica.Identity.IntegrationTests/
  Architecture/
    RevolutReplica.ArchitectureTests/
```

Das Identity-Integrationstestprojekt ist bereits vorhanden. Die übrigen
gezeigten Projekte werden mit der jeweiligen Funktion angelegt. Neue Projekte
der Hauptsolution unter `tests` hinzufügen; der Namespace folgt dem Projektnamen.

## Identity-Integrationstests ausführen

Visual Studio: `RevolutReplica.sln` öffnen und die Tests im Test-Explorer starten.
Das Testprojekt ist auch im Filter `solutions/Backend.slnf` enthalten. Es nutzt
Windows LocalDB mit der Datenbank `RevolutReplica.Identity.Tests`. Die Datenbank
muss existieren und die Identity-Migration muss angewendet sein. Das Projekt prüft
vor Anfragen mit Datenbankzugriff, dass die konfigurierte Datenbank die erwartete
Testdatenbank ist. Es verwendet synthetische Testbenutzer und entfernt die vom
Erfolgstest erstellten Benutzer nach Möglichkeit wieder.

Der Workflow [Backend CI](../.github/workflows/backend-ci.yml) baut das Backend
bei jedem Push und Pull Request. Auf dem GitHub-Runner startet Compose den
SQL-Server-Dienst. Der Workflow erzeugt für diesen Lauf ein Passwort, wendet
die EF-Migrationen auf `RevolutReplica.Identity.Tests` an und führt die
Tests aus `solutions/Backend.slnf` aus. Unter **Actions → Backend CI** zeigt
der Schritt **Run backend tests** die Ergebnisse beider Testprojekte an.

Mit `IDENTITY_TEST_SQL_PASSWORD` verwenden die Identity-Tests den lokalen
SQL-Port `127.0.0.1,1433` des Runners. Ohne diese Variable verwenden sie
weiterhin Windows LocalDB. Der Datenbankname ist in beiden Fällen fest
vorgegeben. Jeder Runner erhält seine eigene Datenbank.

Die OpenIddict-Tests prüfen Discovery, Cookie-Konfiguration und die Ablehnung von
unbekannten Clients, nicht registrierten Redirect-Adressen sowie fehlendem oder
unzulässigem PKCE. Sie legen dafür kurzlebige Clients ausschließlich in der
Testdatenbank an. Weitere Integrationstests prüfen das Browser-Login, den
Antiforgery-Schutz, das Cookie, Rückleitungen und die Kontosperre. Der
Authorization-Code-Flow wird einschließlich Consent, Token-Austausch, falschem
PKCE, erneuter Code-Einlösung, Kontoänderungen und erneuter Anmeldung geprüft.
Der KYC-Endpunkt wird mit echten, im Testablauf ausgestellten Access-Tokens
geprüft. Die Tests decken den aktuellen Status des Tokeninhabers, fehlenden Scope,
ungültige Tokens, Browser-Cookies, ID-Tokens, Kontosperren und gelöschte Benutzer
ab. Nach einer erneuten Code-Einlösung wird auch das widerrufene Access-Token
abgewiesen.

- Unit-Tests prüfen fachliche Regeln und Anwendungsfälle ohne Netzwerk oder Datenbank.
- Integrationstests prüfen APIs, Persistenz und Messaging mit den tatsächlichen
  Abhängigkeiten. SQL-Transaktionen und Nebenläufigkeit mit SQL Server testen.
- Accounts-Tests müssen ausgeglichene Buchungen, Rollback, parallele Transfers,
  Eigentümerprüfung und Wiederholungen mit demselben Idempotenzschlüssel abdecken.
- Architekturtests können später unerlaubte Referenzen zwischen Services und
  zwischen Schichten verhindern.

Nur synthetische Testdaten verwenden. Testausgaben und Coverage-Dateien werden
nicht versioniert.

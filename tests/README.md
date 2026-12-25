# Tests

Dieser Bereich enthält die Integrationstests des Identity-Service. Sie prüfen
die Registrierung gegen eine eigene lokale SQL-Server-LocalDB-Testdatenbank.
Ein erfolgreicher Build ersetzt die Testausführung nicht.

Neue Tests nach dem verantwortlichen Service ordnen:

```text
tests/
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

Die bisherige LocalDB-Konfiguration ist Windows-spezifisch. Für CI auf Linux
muss später ein isolierter SQL-Server-Testdienst konfiguriert werden.

- Unit-Tests prüfen fachliche Regeln und Anwendungsfälle ohne Netzwerk oder Datenbank.
- Integrationstests prüfen APIs, Persistenz und Messaging mit den tatsächlichen
  Abhängigkeiten. SQL-Transaktionen und Nebenläufigkeit mit SQL Server testen.
- Accounts-Tests müssen ausgeglichene Buchungen, Rollback, parallele Transfers,
  Eigentümerprüfung und Wiederholungen mit demselben Idempotenzschlüssel abdecken.
- Architekturtests können später unerlaubte Referenzen zwischen Services und
  zwischen Schichten verhindern.

Nur synthetische Testdaten verwenden. Testausgaben und Coverage-Dateien werden
nicht versioniert.

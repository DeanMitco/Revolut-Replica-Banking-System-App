# Lokal entwickeln

## Visual Studio

Die Hauptsolution ist `RevolutReplica.sln`. Der Projektmappen-Explorer gruppiert
die Projekte unter `src/Clients`, `src/Gateway` und `src/Services`. Dokumentation,
Infrastruktur, Filter und Tests haben eigene Solution-Ordner.

Solution-Ordner dienen nur der Darstellung. Die tatsächlichen Projektpfade bleiben
unter `src/`; Projekte immer an ihrem fachlich passenden Ort anlegen und danach
der Hauptsolution hinzufügen. Die Namen der Solution-Ordner entsprechen den
Repository-Bereichen.

### UI starten

1. Öffne `RevolutReplica.sln` über **Datei → Öffnen → Projekt/Projektmappe**.
2. Wechsle im Projektmappen-Explorer bei Bedarf zur **Projektmappenansicht**.
3. Rechtsklick auf `RevolutReplica.Client` → **Als Startprojekt festlegen**.
4. Wähle **Windows Machine** oder ein eingerichtetes Mobilgerät/Emulatorziel.
5. Starte mit **F5**.

Der MAUI-Client heißt jetzt `RevolutReplica.Client`. Falls Visual Studio noch die
entfernte Client-Solution oder den alten Projektpfad anzeigt, schließe die alte
Solution und öffne die Hauptsolution erneut. Benutzerbezogene `.vs`-/`.suo`-Dateien
gehören nicht in Git.

### Mehrere Projekte starten

`RevolutReplica.slnLaunch` enthält gemeinsame Profile:

| Profil | Gestartete Projekte |
| --- | --- |
| `Client` | MAUI-Client |
| `Backend` | Gateway und alle fünf Services |
| `Full Stack` | Backend und MAUI-Client |

Wähle das Profil in der Startauswahl von Visual Studio. Falls es nicht angezeigt
wird, öffne über den Rechtsklick auf die Solution **Startprojekte konfigurieren**.
Je nach Visual-Studio-Version muss **Multi-Project Launch Profiles** in den
Optionen unter den Vorschaufeatures aktiviert sein. Für den MAUI-Client das
passende Plattformziel auswählen. Die Profile starten keine Docker-Container und
warten nicht auf die Bereitschaft der anderen Prozesse.

Microsoft beschreibt [gemeinsame Startprofile](https://learn.microsoft.com/en-us/visualstudio/ide/how-to-set-multiple-startup-projects?view=visualstudio)
und [Solution-Filter](https://learn.microsoft.com/en-us/visualstudio/msbuild/solution-filters?view=visualstudio).

## Voraussetzungen und Build

`global.json` gibt SDK `10.0.403` als Ausgangsversion und `latestMajor` für die
SDK-Auswahl an. Für den Identity-Service und die Testprojekte mit Ziel `net11.0`
ist mindestens ein passendes .NET-11-SDK erforderlich. Der Backend-Build benötigt
keine MAUI-Workloads.
Für MAUI sind die zum Ziel passenden Workloads, Plattform-SDKs und gegebenenfalls
ein Simulator nötig. Apple-Ziele benötigen eine passende Mac-/Xcode-Buildumgebung.

Alle folgenden Befehle im Repository-Hauptverzeichnis ausführen:

```powershell
# Vollständige Solution, Client auf Windows begrenzt:
dotnet build RevolutReplica.sln -p:ClientTargetFrameworks=net10.0-windows10.0.19041.0

# Backend, auch ohne MAUI-Installation:
dotnet build solutions/Backend.slnf

# Nur der Windows-Client:
dotnet build solutions/Client.slnf -p:ClientTargetFrameworks=net10.0-windows10.0.19041.0

# Optional: Android-Client mit eingerichteter Android-Buildumgebung:
dotnet build solutions/Client.slnf -p:ClientTargetFrameworks=net10.0-android
```

`ClientTargetFrameworks` wird nur im Client-Projekt ausgewertet. Ohne diese
Eigenschaft verwendet das Projekt seine ursprünglichen Plattformziele. Der
Build aller Ziele setzt deshalb sämtliche benötigten Plattform-Tools voraus.

`src/Directory.Build.props` setzt die Backend-Compilerregeln, einschließlich
Warnungen als Fehler. Der MAUI-Bereich besitzt bewusst eine eigene
`src/Clients/Directory.Build.props`; dadurch bleiben seine Buildregeln unabhängig.
`.editorconfig` vereinheitlicht die Formatierung beim Bearbeiten in Visual Studio.

## Lokale Infrastruktur

Docker mit Compose v2 und Linux-Containern wird für SQL Server und RabbitMQ benötigt.
Die Health-Checks prüfen aktuell nur die Erreichbarkeit des jeweiligen Hosts.
Identity verwendet SQL Server für Benutzer; die übrigen Hosts sind noch nicht
mit SQL Server oder RabbitMQ integriert.

Bei einem frischen Clone `.env.example` nach `.env` kopieren und die lokalen
Zugangsdaten setzen. Eine bereits vorhandene `.env` nicht überschreiben.
Die Datei ist von Git ausgeschlossen.

```powershell
# Nur falls .env noch nicht existiert:
Copy-Item .env.example .env
# Anschließend .env bearbeiten.

docker compose config --quiet
docker compose up -d sqlserver rabbitmq
docker compose run --rm sqlserver-init
docker compose ps
```

Der Initialisierungsjob wartet auf SQL Server und legt die Service-Datenbanken
wiederholbar an. Vorhandene Datenbanken bleiben erhalten. Bei Erfolg beendet sich
der Job mit Exitcode 0. Ein normales `docker compose up -d` startet den Job ebenfalls;
Status und Ausgabe sind über `docker compose ps -a` und
`docker compose logs sqlserver-init` sichtbar.

SQL Server läuft unter `localhost,1433`, RabbitMQ-AMQP unter `localhost:5672` und
die RabbitMQ-Verwaltung unter [localhost:15672](http://localhost:15672). Der VHost
heißt `revolutreplica`. Zugangsdaten stehen in der lokalen `.env`.

Compose lädt `.env`; ASP.NET Core tut dies nicht automatisch. Bei der späteren
Integration .NET User Secrets oder Umgebungsvariablen pro Service verwenden.
Die `UserSecretsId` der API-Projekte bleibt erhalten. Das SQL-Konto `sa` dient
nur dem lokalen Bootstrap und der Administration. Für die Implementierung
separate Anwendungskonten und Migration-Zugänge je Datenbank anlegen.

`docker compose down` stoppt die Infrastruktur und erhält die benannten Volumes.
Eine Änderung in `.env` ändert keine bereits in den Volumes gespeicherten
Zugangsdaten. `2022-latest` ist ein aktualisierbarer Entwicklungs-Tag; für eine
spätere Deployment-Pipeline die Images über Digests festlegen.

## Backend-Ports und Health Checks

| Host | HTTP-Port | Eigene SQL-Datenbank |
| --- | --- | --- |
| Gateway | 5000 | Keine |
| Identity & KYC | 5001 | `RevolutReplica.Identity` |
| Accounts & Ledger | 5002 | `RevolutReplica.Accounts` |
| FX | 5003 | `RevolutReplica.Fx` |
| Fraud & Audit | 5004 | `RevolutReplica.FraudAudit` |
| Notifications | 5005 | `RevolutReplica.Notifications` |

Beispiel für einen einzelnen Host:

```powershell
dotnet run --project src/Gateway/RevolutReplica.Gateway --launch-profile http
# In einem zweiten Terminal:
Invoke-RestMethod http://localhost:5000/health/public
```

Alle Hosts haben den Endpunkt `/health/public` mit der Antwort `Healthy`.
Identity hat zusätzlich `/health/ready` mit einer SQL-Verbindungsprüfung.
Die HTTP-Profile binden für die
lokale Entwicklung an localhost. Authentifizierung und TLS-Konfiguration gehören
zur weiteren Implementierung.

## Registrierung und Login über das Gateway

Das Gateway leitet momentan zwei öffentliche `POST`-Routen an Identity weiter:

| Gateway | Identity-Ziel |
| --- | --- |
| `http://localhost:5000/api/v1/auth/register` | `http://localhost:5001/api/v1/auth/register` |
| `http://localhost:5000/api/v1/auth/login` | `http://localhost:5001/api/v1/auth/login` |

In Visual Studio das Profil `Backend` starten oder Identity und Gateway getrennt
starten. `Gateway.http` enthält lokale Anfragen für Health sowie die Validierung
von Registrierung und Login. Die bestehenden Anfragen in `Identity.http` können
ebenfalls mit Port `5000` über das Gateway getestet werden. Identity benötigt seine konfigurierte
Datenbankverbindung; Gateway und Identity laufen als getrennte Prozesse.

Die Routendefinitionen stehen in der `appsettings.json` des Gateways. Das lokale
Ziel `http://localhost:5001/` steht in `appsettings.Development.json` und gilt
für das Entwicklungsprofil. Andere Umgebungen müssen ihr eigenes Identity-Ziel
konfigurieren, zum Beispiel über die Umgebungsvariable
`ReverseProxy__Clusters__identity__Destinations__identity-api__Address`.

Nur diese beiden Routen sind im Gateway eingerichtet. Eine Anmeldung liefert
derzeit noch keinen JWT; Token-Prüfung, geschützte Routen und TLS sind noch nicht
implementiert. Die HTTP-Adressen sind für die lokale Entwicklung vorgesehen.

## OpenIddict Discovery

Das Identity-Projekt besitzt ein `https`-Startprofil mit
`https://localhost:7001` und `http://localhost:5001`. Über HTTPS ist die
OpenID-Connect-Konfiguration unter
`https://localhost:7001/.well-known/openid-configuration` erreichbar. Der Server
ist für Authorization Code mit verpflichtendem PKCE und ausschließlich `S256`
konfiguriert. Nach expliziter Zustimmung stellt der Server einen Code aus,
den der Client bei `/connect/token` mit seinem PKCE-Verifier einlösen kann.

Die OpenIddict-Entwicklungszertifikate werden nur in `Development` registriert.
Andere Umgebungen benötigen gesondert konfigurierte Signier- und
Verschlüsselungszertifikate. Das HTTPS-Entwicklungszertifikat des Webservers ist
unabhängig davon; eine eventuelle Vertrauensstellung kann lokal über
`dotnet dev-certs https --trust` eingerichtet werden.

## Interaktive Anmeldung: aktueller Stand

Der Identity-Service registriert Razor Pages und verwendet für die
Browser-Sitzung das Identity-Anwendungscookie mit Login-Pfad `/account/login`.
Das Cookie ist nur über HTTPS übertragbar, nicht per JavaScript lesbar und nutzt
`SameSite=Lax`. Die Anmeldeseite akzeptiert nur HTTPS, verwendet ASP.NET Core
Identity und berücksichtigt die Kontosperre. Bei späterer TLS-Terminierung an
einem Reverse Proxy müssen vertrauenswürdige Forwarded Headers korrekt konfiguriert
werden, damit der Dienst das ursprüngliche HTTPS-Schema erkennt.
Razor Pages erzwingen bei Formular-POSTs standardmäßig einen Antiforgery-Token;
der Form-Tag-Helper ist in `Pages/_ViewImports.cshtml` registriert.

Zum lokalen Testen Identity mit dem Profil `https` starten und
`https://localhost:7001/account/login` im Browser öffnen. Zugangsdaten müssen zu
einem zuvor registrierten lokalen Testbenutzer gehören. Eine angegebene
`returnUrl` wird ausschließlich akzeptiert, wenn sie lokal ist. Ohne `returnUrl`
führt die Anmeldung auf die einfache Identity-Startseite.

Der bestehende JSON-Endpunkt `/api/v1/auth/login` prüft Zugangsdaten, stellt
aber weder das Browser-Cookie noch einen OpenID-Connect-Token aus. Für den
Authorization-Code-Flow gibt es deshalb eine eigenständige Browser-Anmeldeseite.
Diese Seite gehört zum Identity-Service; das MAUI-Frontend bleibt ein separates
Projekt. Eine gültige OpenIddict-Autorisierungsanfrage leitet unangemeldete
Benutzer zur Browser-Anmeldung weiter und behält die ursprüngliche Anfrage als
lokale Rücksprungadresse. Bei `prompt=none` wird stattdessen `login_required`
an den registrierten Client zurückgegeben. Nach erfolgreicher Anmeldung zeigt
der Identity-Service bei Clients mit expliziter Zustimmung den App-Namen und die
angeforderten Berechtigungen an. Bei `prompt=none` erhält der Client in diesem
Fall `consent_required`. Klickt der Benutzer auf **Ablehnen**, erhält der
registrierte Client `access_denied`. **Erlauben** führt zur Ausgabe eines
einmaligen Autorisierungscodes. Beim Token-Austausch werden Benutzerkonto,
Kontosperre und Security Stamp erneut geprüft.
Anfragen mit `prompt=login` oder `max_age=0` verlangen eine neue Anmeldung für
diese Anfrage. Für `max_age` wird die ursprüngliche Cookie-Ausstellungszeit
verwendet; das Cookie wird deshalb nicht gleitend verlängert.

### Anmeldung im Browser ausprobieren

1. In Visual Studio `RevolutReplica.Identity.Api` als Startprojekt auswählen,
   das Profil **Consent-Browsertest** wählen und **F5** drücken.
2. Der Browser öffnet [den lokalen Testclient](https://localhost:7001/dev/consent).
   Das Profil registriert die öffentliche App `local-consent-browser` beim
   ersten Start in der konfigurierten Entwicklungsdatenbank. OpenIddict erzeugt
   die `request_uri` für die jeweilige Anfrage automatisch.
3. Mit einem lokalen Testbenutzer anmelden. Bei Bedarf vorher die erste
   Registrierungsanfrage in `Identity.http` mit eigenen Testdaten senden.
4. Bei **Lokale Browser-Testapp** auf **Erlauben** klicken. Die Demo löst den
   Code serverseitig ein und zeigt eine Erfolgsmeldung. **Ablehnen** zeigt die
   Bestätigung der Ablehnung. Für einen neuen Durchlauf `/dev/consent` öffnen.

Die Demo hält State und PKCE-Verifier für maximal zehn Minuten in einem durch
ASP.NET Core Data Protection geschützten HttpOnly-Cookie. Eine vorhandene
Demo-Clientregistrierung erhält beim Start die Berechtigung für den Token-Endpunkt.
Die Demo ruft anschließend mit dem Access-Token den eigenen KYC-Status ab und
zeigt ihn an. Die Token-Prüfung am Gateway folgt als nächster Schritt.

## Geschützter KYC-Endpunkt

`GET https://localhost:7001/api/v1/kyc/me` erwartet ein Bearer-Access-Token
für die Audience `identity-api` mit dem Scope `kyc.read`. Der Identity-Service
prüft das Token über OpenIddict einschließlich seines Datenbankeintrags.
Der Benutzer wird anhand des `sub`-Claims geladen; der KYC-Status kommt aktuell
aus der Datenbank. Die Antwort lautet beispielsweise `{"status":"Pending"}`.

Ein fehlendes oder ungültiges Token führt zu HTTP 401. Fehlender Scope und
gesperrte Konten führen zu HTTP 403. Der Endpunkt akzeptiert ausschließlich
Bearer-Tokens. Eine Anmeldung per Browser-Cookie genügt für den API-Zugriff nicht.

## Gateway für Token-Introspection registrieren

Das HTTPS-Profil von Identity veröffentlicht `POST /connect/introspect`, sobald
`OpenIddict:GatewayClientSecret` gesetzt ist. Beim Start registriert Identity
den vertraulichen Client `identity-api` mit der Berechtigung für Introspection.
Die Client-ID entspricht der Audience der KYC-Access-Tokens. Ein neues Secret
wird beim nächsten Start für denselben Datenbankeintrag übernommen.

Für Visual Studio unter **Benutzergeheimnisse verwalten** in den Projekten
`RevolutReplica.Identity.Api` und `RevolutReplica.Gateway` denselben zufällig
generierten Wert unter `OpenIddict:GatewayClientSecret` hinterlegen. Bei einem
Wechsel beide Dienste auf denselben neuen Wert umstellen und neu starten.
Für Compose das Secret der jeweiligen Umgebung als `IDENTITY_GATEWAY_CLIENT_SECRET`
bereitstellen. Compose bindet den Wert als Datei unter
`/run/secrets/OpenIddict__GatewayClientSecret` in den Identity-Container ein.

## Identity lokal mit Docker starten

Voraussetzung ist eine laufende Docker-Engine mit Linux-Containern. Die vorhandene
`.env` um `IDENTITY_CERTIFICATE_PASSWORD` für das Zertifikat und
`IDENTITY_GATEWAY_CLIENT_SECRET` für den Gateway-Client ergänzen.
Anschließend das HTTPS-Entwicklungszertifikat in das ignorierte lokale Verzeichnis
exportieren; für den Platzhalter dasselbe Passwort wie in `.env` einsetzen:

```powershell
New-Item -ItemType Directory -Force .local/identity
dotnet dev-certs https -ep .local/identity/localhost.pfx -p "<IDENTITY_CERTIFICATE_PASSWORD>"
docker compose -f docker-compose.yml -f docker-compose.identity.yml up --build -d identity
docker compose -f docker-compose.yml -f docker-compose.identity.yml ps
Invoke-RestMethod https://localhost:7001/health/ready
```

Port 7001 muss für den Container frei sein. Eine vorher gestartete Identity-Instanz
aus Visual Studio beenden. Bei fehlender lokaler Vertrauensstellung kann das
Zertifikat über `dotnet dev-certs https --trust` eingerichtet werden.

Compose startet SQL Server, führt die EF-Migrationen mit dem einmaligen Dienst
`identity-migrate` aus und startet danach Identity. Der Webprozess läuft als
Nicht-Root-Benutzer. `/health/public` prüft den Prozess, `/health/ready` zusätzlich
die Datenbank. Zertifikat und private Schlüssel werden von außen eingebunden;
Data-Protection-Schlüssel liegen verschlüsselt im Volume `identity-keys`.
Bei späteren Schemaänderungen vor dem Neustart explizit migrieren:

```powershell
docker compose -f docker-compose.yml -f docker-compose.identity.yml build identity
docker compose -f docker-compose.yml -f docker-compose.identity.yml run --rm identity-migrate
docker compose -f docker-compose.yml -f docker-compose.identity.yml up -d identity
```

Diese Compose-Konfiguration ist für den lokalen Container-Test vorgesehen.
Sie verwendet den vorhandenen SQL-Administrator und ein localhost-Zertifikat
für HTTPS sowie OpenIddict. Für das Homelab eigene Datenbankzugänge für Anwendung
und Migrationen, passende Zertifikate, öffentliche Issuer-/Redirect-Adressen
und Backups konfigurieren. Die Browser-Demo ist an die Entwicklungsumgebung
gebunden und wird im Container mit `Production` nicht bereitgestellt.
Die CI baut das Identity-Image nach erfolgreichem Backend-Testlauf.

Die OpenIddict-Integrationstests registrieren nur kurzlebige Test-Clients in der
isolierten Testdatenbank und entfernen sie anschließend. Es existiert dadurch
noch keine dauerhafte MAUI-Clientregistrierung. Deren Client-ID und Redirect-URI
werden beim Aufbau des tatsächlichen Client-Flows festgelegt.

## Neues Projekt hinzufügen

Neue API-Projekte in `src/Services/<Fachbereich>/`, Clients unter `src/Clients/`
und Testprojekte unter `tests/` ablegen. Beispiel für ein späteres Testprojekt:

```powershell
dotnet sln RevolutReplica.sln add tests/Services/Accounts/RevolutReplica.Accounts.UnitTests/RevolutReplica.Accounts.UnitTests.csproj --solution-folder tests/Services/Accounts
```

Der Beispielbefehl setzt ein bereits angelegtes Projekt voraus. Bei neuen
ausführbaren Backend- oder Client-Projekten zusätzlich den betreffenden
`.slnf`-Filter und gegebenenfalls die Startprofile erweitern. Die Mitgliedschaft
in der Anwendung wird ausschließlich über die Hauptsolution gepflegt.

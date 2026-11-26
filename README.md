<p align="center"><img src="src/GameFans/wwwroot/logo.png" width="110"></p>
<h1 align="center">GameFans</h1>
<p align="center">Controllo delle ventole di CPU, case e scheda video che si adatta automaticamente ai giochi.</p>

---

## Come funziona

- **Sul desktop** le ventole seguono le curve del **BIOS** (oppure un profilo a scelta).
- **All'avvio di un gioco** GameFans lo rileva e applica il profilo collegato. Quando chiudi il gioco, dopo un breve ritardo, torna al profilo desktop.
- Se GameFans si chiude o va in crash, le ventole **tornano sotto il controllo del BIOS**.
- **Protezione termica**: oltre le soglie critiche di CPU o GPU, tutte le ventole vanno al 100%.

## Funzionalità

- Dashboard animata: temperature, carico e potenza di CPU e GPU, grafico storico, ventole che girano alla velocità reale
- Editor delle curve: trascini i punti, doppio clic per aggiungerne, clic destro per toglierli, con l'anteprima del punto di lavoro attuale
- Regole per gruppo (CPU / Case / GPU) e personalizzazione per singola ventola, con qualsiasi sensore come sorgente
- Giochi importabili da Steam, dai processi aperti o scegliendo il file .exe, con priorità tra più giochi
- Pulsante "Identifica" per scoprire quale header comanda quale ventola
- Icona nell'area di notifica, avvio con Windows senza richiesta UAC, notifiche
- **Aggiornamenti automatici** da GitHub Releases (Velopack)

## Installazione

1. Scarica `GameFans-win-Setup.exe` dall'ultima [release](https://github.com/marco-broccio/GameFans/releases/latest) ed eseguilo.
2. Al primo avvio, se manca il driver **PawnIO**, l'app propone di installarlo (serve per accedere al chip Super I/O della scheda madre).
3. Se usi software del produttore che controlla le ventole (es. **GIGABYTE Control Center**, Armoury Crate, iCUE), chiudilo o disattivane l'avvio automatico per evitare conflitti.

Requisiti: Windows 10/11 x64 e permessi di amministratore (richiesti per il controllo dell'hardware).

> ⚠️ Alcuni anti-cheat a livello kernel possono segnalare i driver di accesso all'hardware. PawnIO è firmato e pensato per ridurre questi problemi, ma verifica sempre con i giochi che usi.

## Pubblicare una nuova versione

Gli aggiornamenti arrivano automaticamente a chi ha installato l'app:

```powershell
git tag v0.2.0
git push origin v0.2.0
```

La GitHub Action **Release** compila, crea il pacchetto Velopack (installer completo + delta) e pubblica la release. I client installati la scaricano in background e la installano alla chiusura oppure con "Riavvia e aggiorna". Le note di rilascio si scrivono in `CHANGELOG.md`.

## Sviluppo

```powershell
dotnet build src/GameFans/GameFans.csproj
```

- `src/GameFans/Core` – motore: hardware (LibreHardwareMonitor), profili, rilevamento giochi, aggiornamenti
- `src/GameFans/wwwroot` – interfaccia (HTML/CSS/JS dentro WebView2). Aprendo `index.html` in un browser parte una modalità demo con dati simulati.
- Impostazioni e log: `%AppData%\GameFans`

## Componenti di terze parti

- [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) (MPL-2.0): sensori e controllo delle ventole
- [PawnIO](https://pawnio.eu): driver per l'accesso all'hardware
- [Velopack](https://velopack.io) (MIT): installer e aggiornamenti
- [Microsoft WebView2](https://developer.microsoft.com/microsoft-edge/webview2/)

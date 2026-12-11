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
- **Ottimizzazione**: una scansione trova quello che toglie FPS o aggiunge ritardo (frequenza del monitor, accelerazione del mouse, impostazioni di Windows, RAM senza XMP/EXPO, giochi su hard disk, programmi in background); le correzioni automatiche si possono annullare. Misura anche la **latenza DPC** e indica quale driver causa microscatti e audio che gracchia
- **Protezione OLED**: quando ti allontani oscura lo schermo, poi lo rende nero e mette il monitor in standby; riconosce mouse, tastiera, controller e volanti, non interviene durante giochi e video, e bloccando il PC con **Win+L** dopo pochi secondi la luminosità dei monitor va a zero (via DDC/CI)
- **Luminosità a orario**: i monitor che supportano DDC/CI diventano più tenui la sera, con un passaggio graduale e valori diversi per ogni schermo; con un sensore USB Yocto-Light seguono invece la luce della stanza
- **Volante GSI X-29**: colori, luminosità e lampeggio alla pressione dei LED dei tasti, senza SimHub (se SimHub è aperto, i LED restano a lui), più la prova di tasti e assi
- Icona nell'area di notifica, avvio con Windows senza richiesta UAC, notifiche
- **Aggiornamenti automatici** da GitHub Releases (Velopack)

## Installazione

1. Scarica `GameFans-win-Setup.exe` dall'ultima [release](https://github.com/marco-broccio/GameFans/releases/latest) ed eseguilo.
2. Al primo avvio, se manca il driver **PawnIO**, l'app propone di installarlo (serve per accedere al chip Super I/O della scheda madre).
3. Se usi software del produttore che controlla le ventole (es. **GIGABYTE Control Center**, Armoury Crate, iCUE), chiudilo o disattivane l'avvio automatico per evitare conflitti.

Requisiti: Windows 10/11 x64 e permessi di amministratore (richiesti per il controllo dell'hardware).

> ⚠️ Alcuni anti-cheat a livello kernel possono segnalare i driver di accesso all'hardware. PawnIO è firmato e pensato per ridurre questi problemi, ma verifica sempre con i giochi che usi.

### Windows blocca l'installazione o un aggiornamento (Smart App Control)

Su Windows 11, **Smart App Control** fa girare solo le app firmate con un certificato a pagamento o che Microsoft già conosce. GameFans è gratuito e non è firmato, quindi a volte Windows può bloccare il Setup o un aggiornamento ("Smart App Control ha bloccato un'app potenzialmente non sicura").

- Se succede durante un aggiornamento, GameFans resta aperto con la versione attuale, te lo spiega in una finestra e non riprova da solo finché Smart App Control è attivo.
- Per sbloccarlo: **Start › Sicurezza di Windows › Controllo app e browser › Impostazioni di Smart App Control › Disattivato**, poi riavvia il Setup oppure premi **Installa ora** in GameFans.
- Da sapere: su alcune versioni di Windows, una volta disattivato, Smart App Control non si può più riattivare senza reinstallare Windows. Microsoft Defender e SmartScreen restano attivi. GameFans non modifica mai questa impostazione.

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
- [YoctoLib](https://github.com/yoctopuce/yoctolib_cs) di Yoctopuce: lettura del sensore di luce
- [Microsoft WebView2](https://developer.microsoft.com/microsoft-edge/webview2/)

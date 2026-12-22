<p align="center">
  <img src="docs/images/banner.svg" alt="CMR04 Rewind" width="100%">
</p>

<p align="center">
  <a href="https://github.com/kiraokabe-arch/CMR04-Rewind/releases/latest"><img src="https://img.shields.io/github/v/release/kiraokabe-arch/CMR04-Rewind?color=d93a1e&label=download" alt="Ultima release"></a>
  <img src="https://img.shields.io/badge/Windows-10%20%7C%2011-2c2622" alt="Windows 10 e 11">
  <a href="LICENSE"><img src="https://img.shields.io/badge/licenza-MIT-2c2622" alt="Licenza MIT"></a>
  <a href="https://github.com/kiraokabe-arch/CMR04-Rewind/stargazers"><img src="https://img.shields.io/github/stars/kiraokabe-arch/CMR04-Rewind?style=flat&color=d93a1e" alt="Stelle"></a>
</p>

<p align="center">
  <b>Ultrawide. Schermo condiviso in tre sul divano. Controller moderni. Texture 4×.</b><br>
  Un kit di modernizzazione per <b>Colin McRae Rally 04</b> (PC, 2004) che non modifica mai un file del gioco.
</p>

<p align="center">
  <a href="#per-iniziare">Per iniziare</a> ·
  <a href="#cosa-cambia">Funzionalità</a> ·
  <a href="#texture-hd-dal-tuo-dirt-rally-20">Texture HD</a> ·
  <a href="#se-qualcosa-non-va">Problemi</a> ·
  <a href="README.md">English</a>
</p>

![Rewind a 3440×1440, Australia](docs/images/hero.jpg)

## Prima e dopo

Su uno schermo largo il gioco originale taglia l'immagine sopra e sotto e allarga l'HUD.
Stessa partenza, stessa auto, 3440×1440:

| Gioco originale | Con Rewind |
|:---:|:---:|
| ![Originale: visuale tagliata, HUD deformato](docs/images/fov-before.jpg) | ![Rewind: visuale piena, HUD corretto](docs/images/fov-after.jpg) |

## Cosa cambia

**🖥️ Immagine**
- Campo visivo corretto con qualsiasi rapporto d'aspetto: scegli quanta visuale verticale tenere (originale, come 16:9, 16:10 o 4:3)
- HUD e testi widescreen nelle giuste proporzioni
- Erba fino a 240 m (60 nell'originale), alberi e oggetti fino a 2 volte più lontano
- Qualsiasi risoluzione, a schermo intero, senza bordi o in finestra
- Telecamera esterna regolabile e campo visivo separato per ogni visuale

**🛋️ Schermo condiviso**
- 2 giocatori affiancati, o 3 giocatori in 3 colonne, con l'HUD sistemato per ognuno
- Niente più crash alla fine dei rally lunghi, e ogni giocatore vede la sua posizione all'arrivo

**🎮 Controller**
- Xbox e DualSense (USB o Bluetooth), con grilletti separati, sterzo analogico e vibrazione
- Zona morta e curva dello sterzo regolabili

**🌐 Online con gli amici** (versione candidata 0.4.0)
- Crea una lobby, manda il codice di sei caratteri e corri: fino a 8 giocatori e niente da aprire sul router
- Collegamento diretto tra i PC, con un ponte per i router che non lo permettono
- Le partite pubbliche di [cmr04.com](http://cmr04.com), nel launcher e nell'elenco Internet del gioco

**📈 Misuratore delle prestazioni**
- <kbd>F9</kbd> lo mostra davanti al gioco, compatto o completo: FPS, 1% low e un grafico del frame time che si muove a ogni fotogramma
- Uso del processore, del core più carico e della scheda video, temperatura, memoria video, RAM e risoluzione

**⚙️ Comodità**
- Menu in gioco: <kbd>F8</kbd>, o Back + Start sul controller. Quasi tutte le opzioni cambiano mentre giochi
- Subito alla schermata del titolo, <kbd>Alt</kbd>+<kbd>F4</kbd> che funziona, <kbd>F7</kbd> per nascondere l'HUD nelle foto
- Classe di auto casuale nella Partita rapida, e sblocco facoltativo di tutte le auto e le prove senza toccare il salvataggio
- Va bene sui processori con molti core: la libreria di thread del 2003 usata dal gioco non li tiene più tutti occupati a vuoto

### Uno schermo condiviso adatto al tuo monitor

![Tre giocatori in tre colonne](docs/images/split-3.jpg)

![Due giocatori affiancati](docs/images/split-2.jpg)

### Guarda come gira

![Il misuratore completo durante una gara](docs/images/monitor-full.jpg)

![Il misuratore compatto](docs/images/monitor-compact.jpg)

### Cambia le opzioni mentre giochi

| Menu in gioco | Launcher |
|:---:|:---:|
| ![Il menu in gioco durante una gara](docs/images/ingame-menu.jpg) | ![Il launcher](docs/images/launcher-it.png) |

| Il campo visivo, visto prima di giocare | DXVK con un clic |
|:---:|:---:|
| ![La pagina Visuale del launcher](docs/images/launcher-view-it.png) | ![La pagina Download del launcher](docs/images/launcher-downloads-it.png) |

## Per iniziare

Servono la tua copia di Colin McRae Rally 04 per PC, già funzionante, e Windows 10 o 11.

1. Scarica `CMR04Rewind.exe` dall'[ultima release](https://github.com/kiraokabe-arch/CMR04-Rewind/releases/latest) e aprilo.
2. Scegli la cartella che contiene `cmr4.exe`. Il launcher ti dice quali funzionalità supporta la tua copia.
3. Scegli un preset e premi **Installa e gioca**. Da lì in poi ogni modifica si salva da sola.

Per tornare al gioco originale premi **Rimuovi** nella prima pagina.

Quando esce una versione nuova il launcher te lo dice alla prossima apertura e la installa con un clic.

> [!NOTE]
> Il launcher non è firmato digitalmente, quindi la prima volta Windows SmartScreen può mostrare un
> avviso. La pagina della release riporta lo SHA-256, e puoi [compilarlo da te](#compilazione) con un comando.

> [!TIP]
> [DXVK](https://github.com/doitsujin/dxvk) è facoltativo ma consigliato: aggiunge il filtro anisotropico 16× e il limite
> di FPS. La pagina **Download** scarica dalla release ufficiale la versione adatta alla tua scheda video e la installa con un
> clic. Non serve altro: niente pacchetti DirectX, .NET o Visual C++.

## Texture HD, dal tuo DiRT Rally 2.0

| Texture originali | Ricostruite da Rewind |
|:---:|:---:|
| ![Texture originali](docs/images/hd-before.jpg) | ![Texture HD](docs/images/hd-after.jpg) |

Se possiedi anche **DiRT Rally 2.0**, il launcher può ricostruire strade, terreno, rocce e piante di
tutti i paesi fino a 4 volte la risoluzione. Le superfici tengono la disposizione e i colori di CMR04
e prendono la grana fine del materiale DR2 più simile, così il gioco resta riconoscibile.

- Avviene tutto **sul tuo PC**, dalla **tua** copia installata: circa 2–3 minuti per paese e 6 GB in tutto.
- Il risultato va in `Rewind\HD`. I file del gioco restano come sono.
- **Nessuna texture dei due giochi, originale o derivata, è in questo repository o nelle release**: solo
  codice, e l'[elenco](tools/hd/maps) di quale materiale va su quale texture.

## Giocare online

1. Nel launcher apri **Online**, scrivi il tuo nome e premi **Crea lobby**. Il gioco si apre nella lobby e il codice è
   già negli appunti.
2. Manda il codice agli amici. Lo scrivono in **Online**, oppure nel gioco in Rete, Server fisso.
3. Scegli la prova e parti.

Quando i router lo permettono i PC si collegano direttamente, quindi i giocatori di una lobby possono vedere l'indirizzo IP
degli altri: dai il codice solo a chi conosci. Se Windows Firewall chiede di `cmr4.exe`, consentilo.

Tutti devono avere Rewind 0.4.0-rc1 o successivo, dalla [pagina delle release](https://github.com/kiraokabe-arch/CMR04-Rewind/releases): l'ultima versione stabile, la
0.3.0, non ha ancora la pagina **Online**. Le partite in rete locale e gli indirizzi IP scritti a mano funzionano come
sempre. Il servizio che presenta i giocatori è una [piccola funzione open source](online/worker.js) che non salva nulla.

## Come funziona

Il gioco carica `dinput8.dll` dalla propria cartella. Quella di Rewind passa DirectInput a Windows e
modifica il gioco **in memoria** a ogni avvio, secondo le opzioni di `CMR04Rewind.ini`.

Ogni patch trova il suo codice tramite **firme**, non indirizzi fissi, e si applica per intero o per
niente. Se qualcosa non corrisponde al tuo eseguibile, quella funzionalità viene saltata e
`CMR04Rewind.log` dice perché.

Ti incuriosisce il motore? Le [note di reverse engineering](docs/reverse-engineering.md) (in inglese)
parlano di telecamera, HUD, schermo condiviso, file delle piste e memoria.

## Se qualcosa non va

| Problema | Cosa fare |
|---|---|
| "Eseguibile non riconosciuto" | Usa il `cmr4.exe` originale, non uno modificato da un'altra patch |
| Una funzionalità non ha effetto | Cerca `SKIPPED` in `CMR04Rewind.log`, accanto a `cmr4.exe` |
| Il controller non viene rilevato | Accendilo prima di avviare il gioco, poi sceglilo in Opzioni → Controlli |
| Le texture HD non si vedono | Devono stare nella cartella in cui il gioco è stato installato: una copia del gioco altrove legge comunque i file da lì |

Ancora niente? [Apri una segnalazione](https://github.com/kiraokabe-arch/CMR04-Rewind/issues) e allega `CMR04Rewind.log`.

## Compilazione

Installa Visual Studio Build Tools (MSVC x86 e Windows SDK) e il targeting pack di .NET Framework 4.8,
poi lancia `build.cmd`. Il launcher finisce in `out\`.

`tools/hd/build.py` (Python con Pillow) è la versione di riferimento del convertitore di texture, con le
anteprime per scrivere i file di mapping. Quella del launcher è in `src/launcher/hd`.

## Contribuire

Le segnalazioni più utili riguardano altre versioni del gioco, lingue, monitor e controller. Se Rewind
ti ha riportato sulle prove speciali, una ⭐ aiuta altri appassionati a trovarlo.

## Crediti

- **AuToMaNiAk005** per il
  [Colin McRae Rally 04 Widescreen Fix](https://community.pcgamingwiki.com/files/file/2536-colin-mcrae-rally-04-widescreen-fix/)
  originale, il primo lavoro sull'HUD widescreen per questo gioco. Rewind reimplementa la scala
  dell'HUD in modo indipendente.
- Gli autori di [DXVK](https://github.com/doitsujin/dxvk).

## Licenza

[MIT](LICENSE). CMR04 Rewind è un progetto amatoriale, non affiliato né approvato da Codemasters o
Electronic Arts. "Colin McRae Rally", "DiRT Rally" e i nomi collegati sono marchi dei rispettivi
proprietari. Le schermate mostrano i giochi con Rewind e appartengono ai rispettivi titolari.

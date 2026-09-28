# CMR04 Rewind

*[Read in English](README.md)*

Un kit di modernizzazione per **Colin McRae Rally 04** (PC, 2004): campo visivo corretto su
monitor widescreen e ultrawide, HUD widescreen, distanze di visuale maggiori, schermo condiviso
verticale per 2 e 3 giocatori e correzioni per i bug che compaiono nei rally lunghi in
multigiocatore.

Tutto viene applicato **in memoria all'avvio del gioco**: i file del gioco non vengono mai
modificati e basta togliere una DLL per tornare al gioco originale.

> **Stato:** in sviluppo, nessuna release ancora.

## Funzionalità (previste per la v0.1)

| Area | Cosa fa |
|---|---|
| Campo visivo | Camera Hor+ per qualsiasi rapporto d'aspetto: scegli quanta visuale verticale tenere (originale, come 16:9, come 16:10, 4:3 piena) |
| HUD widescreen | Tachimetro, tempi e frecce del copilota mantengono le proporzioni con qualsiasi rapporto d'aspetto |
| Distanze | Erba fino a 240 m, alberi e oggetti fino a 2 volte più lontano, dettaglio alto più lontano |
| Schermo condiviso | 2 giocatori affiancati invece che uno sopra l'altro, 3 giocatori in 3 colonne, HUD sistemato per ogni colonna |
| Partita rapida | Classe di auto casuale a ogni gara (4WD, 2WD, Gruppo B, Bonus), auto casuale per ogni giocatore |
| Sblocchi | Facoltativo: tutte le auto, i rally e le prove disponibili |
| Correzioni | Niente crash alla fine dei rally lunghi a schermo condiviso; ogni giocatore vede la sua posizione all'arrivo |
| Launcher | Scegli la cartella del gioco, imposta risoluzione e opzioni, installa o rimuovi la mod con un clic |

## Requisiti

- La tua copia di Colin McRae Rally 04 per PC, già funzionante sul tuo sistema.
  CMR04 Rewind non contiene file del gioco e non aiuta a procurarselo.
- Windows 10 o 11 (il launcher usa .NET Framework 4.8, che fa parte di Windows).

## Come funziona

- `dinput8.dll` va accanto a `cmr4.exe`. Il gioco la carica da solo: lei passa DirectInput a
  Windows e applica al gioco in memoria le opzioni di `CMR04Rewind.ini`.
- Ogni patch trova il suo codice tramite **firme**, non indirizzi fissi, e ogni funzionalità si
  applica per intero o per niente: se non corrisponde al tuo eseguibile viene saltata e il motivo
  finisce in `CMR04Rewind.log`, invece di rischiare un crash.
- `CMR04Rewind.exe` è il launcher: modifica l'INI, controlla la compatibilità e avvia il gioco.

## Compilazione

Servono Visual Studio Build Tools (MSVC x86 e Windows SDK) e il targeting pack di .NET Framework
4.8. Lancia `build.cmd`. In [docs/](docs/) trovi le note di reverse engineering.

## Crediti

- **AuToMaNiAk005** per il
  [Colin McRae Rally 04 Widescreen Fix](https://community.pcgamingwiki.com/files/file/2536-colin-mcrae-rally-04-widescreen-fix/)
  originale, il primo lavoro sull'HUD widescreen per questo gioco. Rewind reimplementa la scala
  dell'HUD in modo indipendente.
- [DXVK](https://github.com/doitsujin/dxvk) (licenza zlib), incluso facoltativamente nelle release.

## Licenza

[MIT](LICENSE). CMR04 Rewind è un progetto amatoriale, non affiliato né approvato da Codemasters
o Electronic Arts. "Colin McRae Rally" e i nomi collegati sono marchi dei rispettivi proprietari.

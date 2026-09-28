using System.Collections.Generic;
using System.Globalization;

namespace Rewind
{
    // Italian and English texts; Italian when Windows is in Italian.
    static class T
    {
        public static bool Italian = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "it";

        static readonly Dictionary<string, string[]> Texts = new Dictionary<string, string[]>
        {
            // key: { Italian, English }
            { "subtitle", new[] { "Modernizzazione per Colin McRae Rally 04", "Modernization kit for Colin McRae Rally 04" } },
            { "folder", new[] { "Cartella del gioco", "Game folder" } },
            { "browse", new[] { "Sfoglia…", "Browse…" } },
            { "pickFolder", new[] { "Scegli la cartella che contiene cmr4.exe", "Choose the folder that contains cmr4.exe" } },
            { "noExe", new[] { "cmr4.exe non trovato in questa cartella", "cmr4.exe not found in this folder" } },
            { "noFolder", new[] { "Scegli la cartella del gioco", "Choose the game folder" } },
            { "compatible", new[] { "Compatibile: {0} funzionalità disponibili su {1}", "Compatible: {0} of {1} features available" } },
            { "incompatible", new[] { "Eseguibile non riconosciuto: usa il cmr4.exe originale, non modificato da altre patch", "Executable not recognised: use the original cmr4.exe, not modified by other patches" } },
            { "partial", new[] { "Eseguibile già modificato da altre patch: alcune funzioni non disponibili (vedi Info)", "Executable modified by other patches: some features unavailable (see About)" } },
            { "installed", new[] { "Rewind installato", "Rewind installed" } },
            { "notInstalled", new[] { "Rewind non ancora installato in questa cartella", "Rewind not installed in this folder yet" } },
            { "tabDisplay", new[] { "Schermo", "Display" } },
            { "tabView", new[] { "Visuale", "View" } },
            { "tabDistance", new[] { "Distanze", "Draw distance" } },
            { "tabSplit", new[] { "Schermo condiviso", "Split screen" } },
            { "tabGame", new[] { "Gioco", "Game" } },
            { "tabInfo", new[] { "Info", "About" } },
            { "resolution", new[] { "Risoluzione", "Resolution" } },
            { "gameRes", new[] { "Quella scelta nel gioco", "The one chosen in the game" } },
            { "resHint", new[] { "Rewind la applica a ogni avvio, anche se il gioco la reimposta.", "Rewind applies it at every start, even if the game resets it." } },
            { "dxvk", new[] { "DXVK (Direct3D 9 su Vulkan)", "DXVK (Direct3D 9 on Vulkan)" } },
            { "dxvkOn", new[] { "DXVK installato", "DXVK installed" } },
            { "dxvkOff", new[] { "DXVK non installato", "DXVK not installed" } },
            { "dxvkOther", new[] { "C'è un d3d9.dll che non è DXVK: non verrà toccato", "There is a d3d9.dll that is not DXVK: it will not be touched" } },
            { "dxvkInstall", new[] { "Installa DXVK", "Install DXVK" } },
            { "dxvkRemove", new[] { "Rimuovi DXVK", "Remove DXVK" } },
            { "dxvkMissing", new[] { "DXVK non è incluso in questa copia del launcher", "DXVK is not included with this copy of the launcher" } },
            { "aniso", new[] { "Filtro anisotropico", "Anisotropic filtering" } },
            { "fpsCap", new[] { "Limite FPS", "Frame rate limit" } },
            { "none", new[] { "Nessuno", "None" } },
            { "dxvkHint", new[] { "Filtro e limite FPS funzionano solo con DXVK.", "Filtering and the FPS limit work only with DXVK." } },
            { "fov", new[] { "Campo visivo", "Field of view" } },
            { "fovOriginal", new[] { "Originale (vista verticale ridotta sugli schermi larghi)", "Original (less vertical view on wide screens)" } },
            { "fovLike", new[] { "Vista verticale come in {0}", "Vertical view like {0}" } },
            { "fovFull", new[] { "Vista verticale come in 4:3 (la più ampia)", "Vertical view like 4:3 (widest)" } },
            { "fovResult", new[] { "Con {0}x{1}: {2:0.0}° orizzontali (originale {3:0.0}°)", "At {0}x{1}: {2:0.0}° horizontal (original {3:0.0}°)" } },
            { "hud", new[] { "HUD widescreen (tachimetro e riquadri nelle giuste proporzioni)", "Widescreen HUD (speedometer and boxes in the right proportions)" } },
            { "narrowText", new[] { "Restringi anche il testo (disattiva se usi i font modificati di un altro Widescreen Fix)", "Squeeze text too (turn off if you use modified fonts from another widescreen fix)" } },
            { "grass", new[] { "Erba: {0} m (originale 60)", "Grass: {0} m (original 60)" } },
            { "objects", new[] { "Alberi e oggetti: {0:0.0}× più lontano", "Trees and objects: {0:0.0}× farther" } },
            { "detail", new[] { "Dettaglio alto: {0:0.00}× più lontano", "High detail: {0:0.00}× farther" } },
            { "distanceHint", new[] { "Costo in prestazioni minimo: riguarda soprattutto la CPU.", "Small performance cost, mostly on the CPU." } },
            { "splitVertical", new[] { "2 giocatori affiancati (schermo diviso in verticale)", "2 players side by side (vertical split)" } },
            { "splitThree", new[] { "3 giocatori in 3 colonne", "3 players in 3 columns" } },
            { "arrows", new[] { "Frecce del copilota in alto a destra", "Co-driver arrows top right" } },
            { "splitHint", new[] { "Consigliato sui monitor 21:9 e più larghi: ogni giocatore vede quasi quanto su un 4:3.", "Recommended on 21:9 and wider monitors: each player sees about as much as on a 4:3 screen." } },
            { "unlock", new[] { "Sblocca tutte le auto, i rally e le prove (il salvataggio non viene modificato)", "Unlock every car, rally and stage (the save game is not modified)" } },
            { "qrClass", new[] { "Classe di auto nella Partita rapida", "Car class in Quick Race" } },
            { "qrOriginal", new[] { "Originale (sempre 4WD)", "Original (always 4WD)" } },
            { "qrRandom", new[] { "Casuale a ogni gara", "Random every race" } },
            { "finishFix", new[] { "Correzione: ogni giocatore vede la sua posizione all'arrivo", "Fix: every player sees their finishing position" } },
            { "presets", new[] { "Preset:", "Presets:" } },
            { "presetOriginal", new[] { "Originale", "Original" } },
            { "presetRecommended", new[] { "Consigliato", "Recommended" } },
            { "presetMax", new[] { "Massimo", "Maximum" } },
            { "install", new[] { "Salva e installa", "Save and install" } },
            { "uninstall", new[] { "Disinstalla", "Uninstall" } },
            { "play", new[] { "Gioca", "Play" } },
            { "saved", new[] { "Impostazioni salvate e Rewind installato.", "Settings saved and Rewind installed." } },
            { "removed", new[] { "Rewind rimosso: il gioco torna originale.", "Rewind removed: the game is back to original." } },
            { "running", new[] { "Chiudi prima il gioco.", "Close the game first." } },
            { "needAdmin", new[] { "Questa cartella è protetta. Riavviare il launcher come amministratore?", "This folder is protected. Restart the launcher as administrator?" } },
            { "foreignDinput", new[] { "Nella cartella c'è già un dinput8.dll di un'altra mod. Sostituirlo? (verrà salvata una copia come dinput8.dll.rewind-backup)", "The folder already contains a dinput8.dll from another mod. Replace it? (a copy is kept as dinput8.dll.rewind-backup)" } },
            { "report", new[] { "Controllo di compatibilità", "Compatibility check" } },
            { "lastLog", new[] { "Log dell'ultimo avvio del gioco", "Log of the last game start" } },
            { "noLog", new[] { "Il gioco non è ancora stato avviato con Rewind.", "The game has not been started with Rewind yet." } },
            { "about", new[] {
                "CMR04 Rewind è un progetto amatoriale open source (licenza MIT), non affiliato a Codemasters o Electronic Arts. Richiede la tua copia del gioco: non contiene file del gioco.\r\n\r\nGrazie ad AuToMaNiAk005 per il primo Widescreen Fix di CMR04 e agli autori di DXVK.",
                "CMR04 Rewind is an open-source fan project (MIT license), not affiliated with Codemasters or Electronic Arts. It needs your own copy of the game: it contains no game files.\r\n\r\nThanks to AuToMaNiAk005 for the first CMR04 Widescreen Fix and to the DXVK authors." } },
            { "window", new[] { "Modalità", "Mode" } },
            { "windowFull", new[] { "Schermo intero", "Fullscreen" } },
            { "windowBorderless", new[] { "Finestra senza bordi", "Borderless window" } },
            { "windowWindowed", new[] { "In finestra", "Windowed" } },
            { "skipIntros", new[] { "Salta i video e le schermate iniziali (parte dalla schermata del titolo)", "Skip the intro videos and screens (start at the title screen)" } },
            { "tabController", new[] { "Controller", "Controller" } },
            { "padXInput", new[] { "Controller Xbox con grilletti separati, sterzo analogico e vibrazione", "Xbox controllers with separate triggers, analog steering and vibration" } },
            { "padDeadzone", new[] { "Zona morta dello stick: {0}%", "Stick deadzone: {0}%" } },
            { "padCurve", new[] { "Curva dello sterzo: {0:0.0} (1 = lineare)", "Steering curve: {0:0.0} (1 = linear)" } },
            { "padVibration", new[] { "Vibrazione: {0}%", "Vibration: {0}%" } },
            { "padVibrationOff", new[] { "Vibrazione: spenta", "Vibration: off" } },
            { "padPause", new[] { "Start mette in pausa", "Start pauses the game" } },
            { "padHint", new[] { "Una curva più alta rende lo sterzo più fine vicino al centro. Accendi il controller prima di avviare il gioco. In Opzioni → Controlli scegli \"Xbox Controller 1\" e assegna: sterzo = stick sinistro, acceleratore = grilletto destro, freno = grilletto sinistro. Chiudi eventuali programmi che trasformano il controller in tastiera (JoyToKey, Steam Input).", "A higher curve makes steering finer near the centre. Turn the controller on before starting the game. In Options → Controls pick \"Xbox Controller 1\" and assign: steering = left stick, accelerate = right trigger, brake = left trigger. Close programs that turn the controller into a keyboard (JoyToKey, Steam Input)." } },
            { "profile", new[] { "Profilo:", "Profile:" } },
            { "profileNone", new[] { "(nessuno)", "(none)" } },
            { "profileSave", new[] { "Salva profilo…", "Save profile…" } },
            { "profileDelete", new[] { "Elimina profilo", "Delete profile" } },
            { "profileName", new[] { "Nome del profilo (es. \"Da solo 21:9\", \"Divano 3 giocatori\")", "Profile name (e.g. \"Solo 21:9\", \"Couch 3 players\")" } },
            { "profileDeleteAsk", new[] { "Eliminare il profilo \"{0}\"?", "Delete the profile \"{0}\"?" } },
            { "checkUpdates", new[] { "Controlla se c'è una nuova versione all'avvio", "Check for a new version at startup" } },
            { "updateAvailable", new[] { "Nuova versione {0} disponibile ›", "New version {0} available ›" } },
            { "cancel", new[] { "Annulla", "Cancel" } },
            { "chaseDistance", new[] { "Telecamera esterna, distanza: {0:0.0}×", "Chase camera distance: {0:0.0}×" } },
            { "chaseHeight", new[] { "Telecamera esterna, altezza: {0:0.0}×", "Chase camera height: {0:0.0}×" } },
            { "fovPerView", new[] { "Campo visivo per visuale (gradi in più)", "Field of view per view (extra degrees)" } },
            { "fovChaseView", new[] { "Esterna", "Chase" } },
            { "fovCockpitView", new[] { "Abitacolo", "Cockpit" } },
            { "fovBumperView", new[] { "Paraurti", "Bumper" } },
            { "hudSpeedo", new[] { "Tachimetro", "Speedometer" } },
            { "hudTime", new[] { "Tempi", "Times" } },
            { "hudBar", new[] { "Barra di avanzamento", "Progress bar" } },
            { "hudNotes", new[] { "Note del copilota", "Pace notes" } },
            { "altF4", new[] { "Alt+F4 chiude il gioco (anche la X della finestra)", "Alt+F4 quits the game (the window's close button too)" } },
            { "overlay", new[] { "Menu in gioco, senza riavvio (Back + Start sul controller); tasto:", "In-game menu, no restart needed (Back + Start on a controller); key:" } },
            { "hudKey", new[] { "Tasto che nasconde l'HUD in gara (foto e video)", "Key that hides the HUD in a race (photos, videos)" } },
            { "language", new[] { "English", "Italiano" } },
            { "error", new[] { "Errore", "Error" } },
        };

        public static string S(string key)
        {
            string[] v;
            return Texts.TryGetValue(key, out v) ? v[Italian ? 0 : 1] : key;
        }

        public static string F(string key, params object[] args)
        {
            return string.Format(CultureInfo.CurrentCulture, S(key), args);
        }
    }
}

---
name: windows-tweaks-ui
description: Use when designing, redesigning or reviewing the UI of the Windows tweaks/optimizer app (C# WPF + WPF-UI): screens, layout, XAML controls, theming, Fluent/Windows 11 look, tweak cards, apply/revert flows.
---

# UI per l'app di tweak di Windows

Obiettivo: un'app che sembri nata dentro Windows 11 (come Impostazioni, PowerToys, Dev Home), chiara e rassicurante, perché tocca il sistema. L'utente deve sempre sapere **cosa fa un tweak, se è attivo, quanto è rischioso e come tornare indietro**.

## 0. Prima di toccare il codice

1. Individua lo stack del progetto (cerca `.csproj`/XAML, `package.json`, `tauri.conf.json`, `electron`). Non cambiare stack senza chiederlo.
2. Cerca token/temi/componenti già esistenti e usali come fonte di verità.
3. Lo stack del progetto è **C# + WPF**. La libreria grafica di riferimento è **WPF-UI** (NuGet `WPF-UI`, repo lepoco/wpfui): se non è installata, proponi di aggiungerla prima di fare il restyling. Controlla la versione installata nel `.csproj`: i nomi di alcune API cambiano tra la 3.x e la 4.x (vedi sezione 5), quindi verifica sempre contro la versione reale e la WPF-UI Gallery, invece di andare a memoria.
   - Se un giorno il progetto passasse a WinUI 3, usa anche le skill ufficiali Microsoft `winui-design` e `winui-wpf-migration` (repo `microsoft/win-dev-skills`).
4. Per un redesign: prima fai l'inventario delle schermate attuali e dei problemi, proponi la nuova struttura (navigazione + schermata tipo) e falla approvare, poi implementa una schermata alla volta.

## 1. Struttura dell'app

- **Navigazione**: pannello laterale a sinistra (NavigationView o equivalente), mai tab in basso né hamburger custom.
  - Massimo 5–10 voci principali. Raggruppa per obiettivo dell'utente (Privacy, Prestazioni, Aspetto…), non per meccanismo tecnico (Registro, Servizi, Criteri di gruppo).
  - Al massimo due livelli: le macro-aree stanno nel menu, le sottosezioni diventano gruppi con titolo dentro la pagina (o una barra di schede in alto).
  - Voci tipiche: Home/Panoramica · Prestazioni · Privacy e sicurezza · Aspetto · Esplora file · Sistema (servizi, rete, attività) · App (debloat, avvio). In fondo, separati: Profili/Preset · Cronologia/Ripristino · Impostazioni.
- **Barra del titolo** estesa nel contenuto, con la ricerca globale al centro (stile Impostazioni). Deve conservare Snap Layouts e i pulsanti nativi.
- **Home**: stato sintetico (tweak attivi, modifiche in attesa di riavvio, ultimo punto di ripristino), azioni rapide, preset consigliati. Niente grafici decorativi.
- **Pagina categoria**: titolo pagina, breve descrizione, filtri (Tutti / Attivi / Non attivi / Consigliati / Rischiosi), poi gruppi di tweak con sottotitolo.

## 2. La card del tweak (componente centrale)

Ogni tweak è una riga/card in stile `SettingsCard` di Windows:

- Icona Fluent · **Titolo** (cosa ottieni, non il nome della chiave di registro) · descrizione di una riga.
- A destra il controllo: `ToggleSwitch` per on/off, `ComboBox` per scelte multiple, pulsante per azioni una tantum ("Esegui", "Pulisci").
- Badge piccoli e sobri, solo se pertinenti: `Richiede admin` (icona scudo), `Riavvio richiesto`, `Disconnessione richiesta`, livello di rischio.
- Espandibile per i dettagli tecnici: chiavi di registro/comandi/servizi coinvolti, valore attuale vs nuovo, versione di Windows supportata, link alla documentazione.
- Stato "non supportato su questa build" = card disabilitata con motivo visibile, non nascosta.

### Rischio
Tre livelli, comunicati con testo + icona, non solo colore:
- **Sicuro** (nessun badge o badge neutro)
- **Attenzione** (giallo/arancio di sistema, icona avviso)
- **Avanzato/Rischioso** (rosso di sistema): richiede conferma con dialog che spiega le conseguenze e come annullare.

## 3. Flussi di applicazione e ripristino

- Decidi e mantieni **un solo modello**:
  - *Immediato*: il toggle applica subito; mostra uno spinner nel controllo durante l'operazione e un `InfoBar` in caso di errore.
  - *In coda*: le modifiche si accumulano, una barra fissa in basso mostra "N modifiche in sospeso — Applica / Annulla" con anteprima dell'elenco.
- Prima di modifiche rischiose o in blocco: proponi di creare un **punto di ripristino** (checkbox preselezionata).
- Dopo l'applicazione: notifica di successo con "Annulla" e, se serve, "Riavvia ora / Più tardi".
- **Cronologia**: elenco delle modifiche con data, stato e pulsante "Ripristina" per ciascuna; "Ripristina tutto" con conferma.
- **Preset/Profili**: anteprima di cosa cambia (diff: attuale → nuovo) prima di applicare. Importa/esporta.
- Elevazione UAC: avvisa prima di attivarla, non a sorpresa; se l'app non è elevata, i tweak che richiedono admin mostrano il badge e un pulsante "Riavvia come amministratore".
- Ricerca: cerca su titolo, descrizione, sinonimi e nomi tecnici; i risultati mostrano la categoria di appartenenza.

## 4. Linguaggio visivo (Fluent / Windows 11)

**Materiali**: Mica come sfondo della finestra (Mica Alt se a schede); Acrylic solo su superfici temporanee (menu, flyout). Profondità con variazioni tonali, non ombre pesanti.

**Angoli**: 8 px finestre, dialog e flyout; 4 px controlli e card impostazioni; 0 px in griglie dense.

**Tipografia**: Segoe UI Variable (fallback Segoe UI). Rampa:
- Caption 12/16 · Body 14/20 · Body Strong 14/20 semibold · Subtitle 20/28 semibold · Title 28/36 semibold · Title Large 40/52 semibold.
- Titolo pagina = Title; titoli gruppo = Body Strong; testo card = Body; descrizioni = Body/Caption in colore secondario. Maiuscole solo a inizio frase.

**Spaziatura**: griglia a 4 px. 4 tra card dello stesso gruppo (stile Impostazioni), 8 tra controlli correlati, 24–32 tra gruppi, padding interno card 16, margini pagina 36–56 ai lati. Larghezza massima contenuto ~1000 px.

**Colore**: solo risorse di tema, mai hex hardcoded nei componenti. Accento = colore di sistema dell'utente. Colori semantici di sistema per successo/attenzione/errore. Supporta Chiaro, Scuro e Contrasto elevato, seguendo il tema di Windows di default.

**Icone**: icone Fluent, 16 px nei controlli, 20–24 px nelle card; niente FontAwesome/Material. In WPF-UI usa `SymbolIcon` (Fluent System Icons, es. `{ui:SymbolIcon Shield24}`, `Home24`, `Settings24`, `ArrowUndo24`, `Warning24`), una sola famiglia in tutta l'app.

**Movimento**: animazioni di sistema brevi (entrata pagina, espansione); nulla di decorativo; rispetta "Effetti animazione" disattivati.

## 5. Implementazione in WPF + WPF-UI

### Mappa concetto → controllo
| Serve | Usa |
|---|---|
| Finestra principale con Mica | `ui:FluentWindow` (`WindowBackdropType="Mica"`, `ExtendsContentIntoTitleBar="True"`) |
| Barra del titolo | `ui:TitleBar` (non costruirne una a mano) |
| Menu laterale | `ui:NavigationView` con `MenuItems` / `FooterMenuItems` e `TargetPageType` |
| Ricerca globale | `ui:AutoSuggestBox` (nella TitleBar o in `NavigationView.AutoSuggestBox`) |
| Card di un tweak | `ui:CardControl` (header a sinistra, controllo a destra) |
| Tweak con dettagli tecnici | `ui:CardExpander` |
| On/off | `ui:ToggleSwitch` |
| Avviso nella pagina | `ui:InfoBar` (`Severity` Informational/Success/Warning/Error) |
| Conferma dopo un'azione, con Annulla | `ISnackbarService` + `ui:SnackbarPresenter` |
| Conferma per tweak rischiosi | `IContentDialogService` + `ui:ContentDialog` |
| Testi | `ui:TextBlock` con `FontTypography` (Caption, Body, BodyStrong, Subtitle, Title, TitleLarge) |
| Operazione in corso | `ui:ProgressRing` piccolo accanto al controllo |

### Setup tema (App.xaml)
```xml
<Application.Resources>
  <ResourceDictionary>
    <ResourceDictionary.MergedDictionaries>
      <ui:ThemesDictionary Theme="Dark" />
      <ui:ControlsDictionary />
    </ResourceDictionary.MergedDictionaries>
  </ResourceDictionary>
</Application.Resources>
```
`xmlns:ui="http://schemas.lepo.co/wpfui/2022/xaml"`. Nel costruttore della finestra principale chiama `SystemThemeWatcher.Watch(this);` così tema e accento seguono Windows. Cambio manuale dal menu Impostazioni: `ApplicationThemeManager.Apply(ApplicationTheme.Light/Dark)`.

### Finestra principale (scheletro)
```xml
<ui:FluentWindow x:Class="App.MainWindow"
    ExtendsContentIntoTitleBar="True"
    WindowBackdropType="Mica"
    WindowCornerPreference="Round"
    MinWidth="640" MinHeight="480">
  <Grid>
    <Grid.RowDefinitions>
      <RowDefinition Height="Auto" />
      <RowDefinition Height="*" />
    </Grid.RowDefinitions>
    <ui:TitleBar Grid.Row="0" Title="Nome App" />
    <ui:NavigationView Grid.Row="1" x:Name="RootNavigation"
        PaneDisplayMode="Left" IsBackButtonVisible="Collapsed">
      <ui:NavigationView.MenuItems>
        <ui:NavigationViewItem Content="Home" Icon="{ui:SymbolIcon Home24}"
            TargetPageType="{x:Type pages:HomePage}" />
        <ui:NavigationViewItem Content="Privacy" Icon="{ui:SymbolIcon Shield24}"
            TargetPageType="{x:Type pages:PrivacyPage}" />
        <!-- Prestazioni, Aspetto, Esplora file, Sistema, App -->
      </ui:NavigationView.MenuItems>
      <ui:NavigationView.FooterMenuItems>
        <ui:NavigationViewItem Content="Cronologia" Icon="{ui:SymbolIcon History24}"
            TargetPageType="{x:Type pages:HistoryPage}" />
        <ui:NavigationViewItem Content="Impostazioni" Icon="{ui:SymbolIcon Settings24}"
            TargetPageType="{x:Type pages:SettingsPage}" />
      </ui:NavigationView.FooterMenuItems>
      <ui:NavigationView.ContentOverlay>
        <ui:SnackbarPresenter x:Name="SnackbarPresenter" />
      </ui:NavigationView.ContentOverlay>
    </ui:NavigationView>
    <!-- host per i ContentDialog: ContentPresenter (3.x) o ui:ContentDialogHost (4.x), coprendo tutte le righe -->
  </Grid>
</ui:FluentWindow>
```

### Card di un tweak (template riutilizzabile)
Crea un unico `DataTemplate`/UserControl `TweakCard` legato a un `TweakViewModel` e usalo ovunque; niente card fatte a mano pagina per pagina.
```xml
<ui:CardExpander Icon="{ui:SymbolIcon EyeOff24}" Margin="0,0,0,4">
  <ui:CardExpander.Header>
    <Grid>
      <Grid.ColumnDefinitions>
        <ColumnDefinition Width="*" />
        <ColumnDefinition Width="Auto" />
      </Grid.ColumnDefinitions>
      <StackPanel VerticalAlignment="Center">
        <StackPanel Orientation="Horizontal">
          <ui:TextBlock FontTypography="Body" Text="{Binding Title}" />
          <!-- badge: Admin / Riavvio / Rischio, visibili solo se pertinenti -->
        </StackPanel>
        <ui:TextBlock FontTypography="Caption" Appearance="Secondary"
            Text="{Binding Description}" TextWrapping="Wrap" />
      </StackPanel>
      <ui:ToggleSwitch Grid.Column="1" IsChecked="{Binding IsEnabled}"
          IsEnabled="{Binding IsSupported}"
          AutomationProperties.Name="{Binding Title}" />
    </Grid>
  </ui:CardExpander.Header>
  <!-- dettagli: chiavi di registro / comandi / servizi, valore attuale → nuovo, build supportate -->
</ui:CardExpander>
```
Per tweak senza dettagli usa `ui:CardControl` con lo stesso header. Spazio tra card dello stesso gruppo: 4 px; titolo gruppo `FontTypography="BodyStrong"` con 24–32 px sopra.

### Colori e badge
- Solo `DynamicResource` dai dizionari WPF-UI, mai hex: `TextFillColorPrimaryBrush`, `TextFillColorSecondaryBrush`, `CardBackgroundFillColorDefaultBrush`, `ControlStrokeColorDefaultBrush`, `SystemFillColorSuccessBrush`, `SystemFillColorCautionBrush`, `SystemFillColorCriticalBrush`, `AccentFillColorDefaultBrush`. Usa `DynamicResource` (non `StaticResource`) per i pennelli del tema, altrimenti il cambio tema non si aggiorna.
- Badge = `Border` con `CornerRadius="4"`, padding 6,2, testo Caption, sfondo con il pennello semantico a bassa opacità + icona. Il rischio va sempre scritto, non solo colorato.

### Architettura
- MVVM con **CommunityToolkit.Mvvm** (`[ObservableProperty]`, `[RelayCommand]` asincroni per applicare i tweak, così la UI non si blocca).
- Generic Host + DI (`Microsoft.Extensions.Hosting`): registra `INavigationService`, `ISnackbarService`, `IContentDialogService`, i servizi dei tweak e le pagine. Il provider delle pagine si chiama `IPageService` nella 3.x e `INavigationViewPageProvider` nella 4.x: verifica nella versione installata.
- La logica dei tweak (registro, servizi, PowerShell) sta in servizi separati con un'interfaccia comune (`Apply`, `Revert`, `GetCurrentState`, `RequiresAdmin`, `RequiresRestart`, `Risk`), mai nel code-behind delle viste.
- Le operazioni girano fuori dal thread UI; durante l'esecuzione il toggle mostra un `ProgressRing` ed è disabilitato.
- Pubblica self-contained (con trimming) o con Native AOT dove compatibile, così l'utente non deve installare .NET.

### Da evitare in WPF
- `Window` normale al posto di `FluentWindow`, o `WindowStyle="None"` con barra del titolo fatta a mano.
- Stili/`ControlTemplate` custom che sovrascrivono i controlli WPF-UI (perdi tema scuro, contrasto elevato e focus).
- `StaticResource` per i pennelli del tema, colori hex nei XAML.
- Mescolare controlli WPF standard non stilizzati con quelli WPF-UI nella stessa pagina.
- Logica nel code-behind, operazioni sul thread UI, `MessageBox` al posto di `ContentDialog`/`InfoBar`.

## 6. Accessibilità

- Tutto raggiungibile da tastiera, ordine di tab logico, focus visibile (focus visual di sistema).
- Nomi accessibili su toggle e pulsanti-icona (es. "Disattiva telemetria").
- Contrasto ≥ 4.5:1 per il testo; il rischio non comunicato solo col colore.
- Testo scalabile (impostazione "Dimensione testo" di Windows) senza tagli.

## 7. Scrittura

- Titoli orientati al risultato: "Mostra le estensioni dei file", non "HideFileExt = 0".
- Descrizioni in una frase: cosa cambia per l'utente.
- Pulsanti con verbi chiari: Applica, Annulla, Ripristina, Riavvia ora.
- Errori: cosa è successo + cosa fare ("Accesso negato. Riavvia l'app come amministratore.").

## 8. Checklist finale (da eseguire prima di consegnare)

- [ ] Sembra un'app di Windows 11 accanto a Impostazioni (Mica, Segoe UI Variable, angoli corretti, barra del titolo nativa).
- [ ] Menu laterale con al massimo 10 voci principali, raggruppate per obiettivo dell'utente.
- [ ] Ogni tweak mostra stato, rischio, requisiti (admin/riavvio) e si può annullare.
- [ ] Esiste un percorso di ripristino (cronologia o punto di ripristino) visibile.
- [ ] Nessun colore hardcoded; testato in Chiaro, Scuro e Contrasto elevato.
- [ ] Finestra stretta (~640 px): navigazione compatta, nulla tagliato.
- [ ] Navigazione da tastiera completa.
- [ ] Nessun anti-pattern: hamburger custom, tab in basso, scrollbar custom, ombre CSS pesanti, Acrylic sulla finestra principale, icone non Fluent, toggle stile iOS.
- [ ] WPF: finestra `FluentWindow` con Mica, `SystemThemeWatcher` attivo, tutti i pennelli in `DynamicResource`, un solo template `TweakCard` riutilizzato, comandi asincroni.
- [ ] Se possibile, cattura uno screenshot dell'app in esecuzione e confrontalo con questa checklist.

## Riferimenti

- Linee guida di design Windows: https://learn.microsoft.com/windows/apps/design/
- NavigationView: https://learn.microsoft.com/windows/apps/design/controls/navigationview
- Fluent 2: https://fluent2.microsoft.design
- WPF-UI: https://github.com/lepoco/wpfui · documentazione https://wpfui.lepo.co/documentation/ · app WPF-UI Gallery (Microsoft Store) per vedere ogni controllo
- Skill ufficiali Microsoft: https://github.com/microsoft/win-dev-skills
- App modello: Impostazioni di Windows 11, PowerToys, Dev Home, Windows Terminal (impostazioni).

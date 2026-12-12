# FAMY AI

FAMY AI est un photobooth Windows qui importe les portraits manuellement ou depuis LumaBooth, les transforme selon 24 styles et permet de les enregistrer ou de les imprimer. La simulation locale permet d’essayer le parcours hors ligne. Pour une transformation réelle, l’application utilise OpenRouter.

## Installation et lancement

Il faut Windows 10 ou 11 en 64 bits, .NET Framework 4.8 ou ultérieur et Windows PowerShell. Le script utilise le compilateur .NET Framework de Windows. La compilation se fait hors ligne, sans paquet NuGet ni SDK .NET à installer.

Après avoir cloné ou téléchargé le projet, ouvrez PowerShell dans son dossier et lancez la compilation.

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

- **Mode portable.** Ouvrez `dist\FAMY AI\FAMY AI.exe`. Gardez le fichier `FAMY AI.exe.config`, le catalogue `modes.json` et le dossier `illustrations` à côté de l’exécutable.
- **Installation Windows.** Lancez `dist\FAMY-AI-Setup-1.1.2.exe`. L’installateur crée des raccourcis sur le Bureau et dans le menu Démarrer pour le compte courant. Les mises à jour et la désinstallation conservent les données locales. L’installateur produit par le script est sans signature numérique.

## Premier essai

1. Sur l’accueil, choisissez **Français** ou **English**. Le choix s’applique immédiatement et est conservé au prochain lancement.
2. Laissez **Simulation gratuite locale** activée. Importez par exemple `illustrations/paris.jpg` pour essayer le parcours avec une image fournie.
3. Choisissez un style et cliquez sur **Lancer**. Déplacez le séparateur avant/après à la souris ou avec les flèches du clavier.
4. Enregistrez le résultat en JPG ou PNG, ou ouvrez l’aperçu d’impression. Cliquez sur **Terminer la session** pour retirer la photo de l’écran.

La simulation applique le même traitement local à tous les styles et affiche un coût de 0 USD. Les vignettes du catalogue représentent les thèmes des styles par des illustrations sans personnes.

## Configuration de la borne

### LumaBooth et impression

- Dans **Opérateur → LumaBooth**, sélectionnez le dossier des originaux de l’événement LumaBooth. FAMY détecte les JPG, JPEG et PNG lorsque les fichiers se stabilisent. **Photo LumaBooth** ouvre la dernière capture complète. Les captures suivantes restent en attente pendant une session.
- Dans **Impression**, sélectionnez un dossier d’exports distinct et la file Windows de l’imprimante. L’aperçu propose le 10 × 15 cm ou l’A4 et le nombre d’exemplaires. Le pilote gère les marges et le sans bordure. Le 4 × 6 pouces peut servir de format proche sur un pilote qui le propose. Validez un tirage sur chaque imprimante utilisée, par exemple la HP ENVY Inspire 7200 ou la DNP DS620.
- Dans **Accès et données**, définissez un code opérateur de 6 à 12 chiffres pour activer le mode kiosque. Le code donne accès aux réglages nécessaires pour quitter le kiosque ou fermer l’application.

### OpenRouter

1. Renseignez la variable d’environnement `OPENROUTER_API_KEY` avant de lancer FAMY AI, ou saisissez la clé dans **Opérateur → OpenRouter**, cliquez sur **Tester la connexion**, puis sur **Enregistrer la clé**. La variable est prioritaire pour l’application et le diagnostic. Windows DPAPI chiffre la clé enregistrée dans l’interface pour le compte courant.
2. Dans **Modèles IA**, actualisez la liste et enregistrez un modèle par défaut. Dans **Styles et prompts**, vous pouvez remplacer le modèle ou le prompt d’un style. Les prompts intégrés sont en anglais.
3. Dans **OpenRouter**, renseignez le `provider_tag` du fournisseur validé. Pour toute photo comportant un mineur, FAMY exige une autorisation parentale déclarée, un fournisseur explicitement autorisé et un endpoint à rétention zéro. Pour les adultes, les conditions de rétention du fournisseur s’appliquent. [Documentation sur la rétention OpenRouter](https://openrouter.ai/docs/guides/privacy/data-collection)
4. Désactivez la simulation et enregistrez. Chaque génération réelle requiert une confirmation du transfert et des frais éventuels. Le comparateur envoie la même photo et le même prompt à deux à quatre modèles. Chaque demande peut être facturée. En cas de délai dépassé, vérifiez l’activité OpenRouter avant de relancer. [Documentation OpenRouter sur la génération d’images](https://openrouter.ai/docs/guides/overview/multimodal/image-generation)

Le diagnostic local est accessible via `Diagnostic-OpenRouter.cmd` ou `Diagnostic-OpenRouter.ps1`. Le script PowerShell accepte `-Anonymous` pour diagnostiquer la connectivité sans clé et `-AppPath` pour pointer vers un autre exécutable.

### Réglages locaux et confidentialité

L’application conserve le choix de langue, les réglages, l’historique, la clé chiffrée et les éventuelles copies gérées dans `%LOCALAPPDATA%\FAMY AI\Data`. L’historique garde jusqu’à 300 entrées. Une conservation de 0 jour désactive les copies automatiques. Au-delà, les copies gérées expirent selon le délai choisi. Les originaux et les exports restent dans leurs dossiers respectifs.

Le fichier `.env.example` documente les variables facultatives. L’exécutable lit l’environnement du processus. Depuis PowerShell, vous pouvez saisir la clé sans l’afficher et lancer FAMY AI avec l’interface en anglais. Le choix de langue enregistré sur l’accueil est prioritaire.

```powershell
$env:OPENROUTER_API_KEY = [System.Net.NetworkCredential]::new('', (Read-Host 'Clé OpenRouter' -AsSecureString)).Password
$env:FAMY_LANGUAGE = 'en'
& '.\dist\FAMY AI\FAMY AI.exe'
```

Le dépôt exclut les fichiers `.env`, les données de session, les photos privées, les dépendances et les sorties de compilation. Le dossier local `demos` est réservé aux anciens visuels et est exclu du suivi Git. Les 24 JPG dans `illustrations` servent au catalogue et à l’essai hors ligne.

## Code source et vérification

- `Booth.cs`, `DesktopUi.cs` et `Theme.xaml` portent le parcours client et le thème WPF.
- `Operator.cs` gère les réglages, l’historique et la comparaison de modèles.
- `BoothServices.cs` gère les captures LumaBooth et l’impression. `PhotoCore.cs` gère les images, le stockage et le client OpenRouter.
- `Localization.cs` porte le texte de l’application et de l’installateur. `modes.json` contient les noms et descriptions bilingues, les visuels et les prompts.
- `Setup.cs` construit l’installateur à partir de la sortie portable. `Validation.cs` contient les vérifications intégrées.

Les vérifications Windows ci-dessous utilisent des données de test isolées et un transport OpenRouter simulé. Le test d’impression virtuelle utilise la file **Microsoft Print to PDF**.

```powershell
$app = Join-Path $PWD 'dist\FAMY AI\FAMY AI.exe'
$run = [Guid]::NewGuid().ToString('N')
$checks = @(
    @{ Flag = '--core-test'; Folder = 'tests' },
    @{ Flag = '--verify'; Folder = 'tests' },
    @{ Flag = '--virtual-print-test'; Folder = 'print' }
)
foreach ($check in $checks) {
    $out = Join-Path $PWD ('.verification\' + $check.Folder + '-' + $run)
    $process = Start-Process -FilePath $app -ArgumentList $check.Flag, ('"' + $out + '"') -WindowStyle Hidden -Wait -PassThru
    if ($process.ExitCode -ne 0) { throw "Échec de $($check.Flag). Consultez $out\validation.log." }
    Get-Content -LiteralPath (Join-Path $out 'validation.log') -Encoding UTF8
}
```

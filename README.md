# FAMY AI

FAMY AI est un photobooth Windows qui importe les portraits manuellement ou depuis LumaBooth, les transforme selon 24 styles et permet de les enregistrer ou de les imprimer. La simulation locale permet d’essayer le parcours hors ligne. Pour une transformation réelle, l’application utilise OpenRouter.

L’application est destinée aux **personnes majeures ayant signé leur autorisation avant la séance**. L’opérateur vérifie les autorisations et les conditions du fournisseur avant l’événement. Les catégories artistiques du catalogue restent inchangées.

## Installation et lancement

Il faut Windows 10 ou 11 en 64 bits, .NET Framework 4.8 ou ultérieur et Windows PowerShell. Le script utilise le compilateur .NET Framework de Windows. La compilation se fait hors ligne, sans paquet NuGet ni SDK .NET à installer.

Après avoir cloné ou téléchargé le projet, ouvrez PowerShell dans son dossier et lancez la compilation.

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

Le script vérifie les 24 entrées et les chemins des illustrations. Il prépare les deux livrables dans un dossier temporaire puis remplace la version précédente. Gardez les fichiers personnels hors de `dist\FAMY AI` et du dossier installé `Application`. Un élément supplémentaire ou un lien dans ces dossiers peut bloquer le remplacement pour éviter une suppression involontaire.

- **Mode portable.** Ouvrez `dist\FAMY AI\FAMY AI.exe`. Gardez le fichier `FAMY AI.exe.config`, le catalogue `modes.json` et le dossier `illustrations` à côté de l’exécutable.
- **Installation Windows.** Lancez `dist\FAMY-AI-Setup-1.1.2.exe`. L’installateur crée des raccourcis sur le Bureau et dans le menu Démarrer pour le compte courant. Les mises à jour et la désinstallation conservent les données locales. L’installateur produit par le script est sans signature numérique.

## Premier essai

1. Sur l’accueil, choisissez **Français** ou **English**. Le choix s’applique immédiatement et est conservé au prochain lancement.
2. Laissez **Simulation gratuite locale** activée. Importez par exemple `illustrations/paris.jpg` pour essayer le parcours avec une image fournie.
3. Choisissez un style et cliquez sur **Lancer**. Déplacez le séparateur avant/après à la souris ou avec les flèches du clavier.
4. Enregistrez le résultat en JPG ou PNG, ou ouvrez l’aperçu d’impression. Cliquez sur **Terminer la session** pour retirer la photo de l’écran.

La simulation applique le même traitement local à tous les styles et affiche un coût de 0 USD. Les vignettes du catalogue représentent les thèmes des styles par des illustrations sans personnes.

## Configuration de la borne

### Accès opérateur et kiosque

Dans **Opérateur → Accès et données**, définissez un code de 6 à 12 chiffres, choisissez l’inactivité de 30 à 3 600 secondes (120 par défaut) et activez le kiosque. Enregistrez puis revenez à l’accueil. Le code reste nécessaire pour rouvrir les réglages, même hors kiosque. Pour fermer la borne, déverrouillez les réglages puis utilisez Alt+F4. Le code est dérivé avec PBKDF2, 120 000 itérations et un sel aléatoire de 24 octets. Quatre essais incorrects imposent 30 secondes d’attente dans le processus en cours.

Le kiosque applicatif ne verrouille pas le compte Windows. Utilisez un compte dédié à droits limités, restreignez l’accès aux dossiers et aux raccourcis système et gardez le poste sous surveillance. Ne laissez pas un sélecteur Windows ou un dialogue de pilote ouvert devant le public. Le logiciel ne peut pas identifier une personne qui reprend une session encore ouverte.

**Terminer la session** ramène à un écran neutre. La borne retire les images, les comparaisons, les aperçus et les choix propres au portrait. En kiosque, un compte à rebours apparaît pendant les 15 dernières secondes d’inactivité. Une interaction relance le délai. Les traitements en cours, notamment génération, impression et export, suspendent l’expiration. L’expiration ne demande aucune annulation réseau et ne sélectionne aucune photo en attente. La libération des références ne garantit pas l’effacement cryptographique de la mémoire.

### LumaBooth

Choisissez, dans **Opérateur → LumaBooth**, un dossier direct réservé aux originaux de l’événement. Séparez-le de tout dossier d’exports et du stockage interne. Utilisez des fichiers JPEG ou PNG avec des noms uniques et des horodatages locaux fiables. Les liens et jonctions sont refusés. Les images sont limitées à 60 000 000 octets, 60 millions de pixels et 65 535 pixels par côté. Le rendu normalisé corrige l’orientation EXIF et limite le grand côté à 4 096 pixels.

- La surveillance compare plusieurs observations, attend au moins 1,3 seconde depuis la dernière écriture et vérifie la stabilité pendant la lecture. Une photo incomplète peut être reprise après modification. Un doublon récent est reconnu par l’empreinte de l’image normalisée.
- En kiosque, la réception automatique et **Photo LumaBooth** utilisent la file de la session. Une nouvelle capture doit avoir été créée **et** modifiée après la dernière limite de session (démarrage, changement de dossier ou de mode, fin de session ou sortie des réglages vers l’accueil vide). Les fichiers déjà présents, y compris au redémarrage, et ceux dont l’écriture avait commencé avant cette limite restent accessibles à l’opérateur. Un fichier copié avec une date ancienne peut donc nécessiter une reprise manuelle.
- Pendant une séance, les captures suivantes ne remplacent pas le portrait. À la fin de la séance, elles sortent de la file client, y compris si un scan finit plus tard. La surveillance borne son suivi aux 2 048 fichiers admissibles les plus récents, à 2 048 empreintes et à 64 captures en attente. Évitez les dépôts massifs et le recyclage de noms.
- Pour récupérer une capture écartée, ouvrez **Opérateur → LumaBooth → Reprendre une photo** et sélectionnez-la manuellement. Hors kiosque, l’import libre et la recherche du dernier fichier lisible restent disponibles. N’utilisez pas ce mode avec le public.

### Exports et impression

Dans **Opérateur → Impression**, choisissez un dossier distinct et une file Windows. Sans dossier configuré, le dossier Images du compte sert de proposition. En kiosque, l’export est direct, avec un nom unique. Un fichier existant est refusé.

**Partage** est activé par défaut et imposé en kiosque. Les pixels sont réencodés sans reprendre les champs personnels EXIF ou GPS du fichier. Vérifiez aussi ce qui est visible sur la photo. Hors kiosque, décocher cette option permet de conserver les octets et les métadonnées de la source si le format correspond. La conversion dans un autre format réencode l’image. **Utiliser l’original** choisit le portrait initial pour l’export ou le tirage.

L’aperçu centre et recadre en portrait ou paysage pour le 10 × 15 cm ou l’A4. Choisissez de 1 à 10 exemplaires. Le pilote gère les marges et le sans bordure. Le 4 × 6 pouces peut remplacer le 10 × 15. Le message d’envoi confirme la soumission à Windows. Vérifiez la file et le tirage physique avant de recommencer. Privilégiez une imprimante physique sans boîte de dialogue en kiosque. Les noms de files contenant PDF, XPS, OneNote, Fax ou Print to File sont refusés dans ce mode. Ce filtre ne détecte pas tous les pilotes interactifs.

### Clé OpenRouter

1. Définissez `OPENROUTER_API_KEY` avant le lancement ou utilisez **Opérateur → OpenRouter**. La variable d’environnement du processus est prioritaire pour la génération, le catalogue et le diagnostic. La suppression de la clé locale laisse cette variable active. Retirez-la dans l’environnement de lancement et redémarrez pour changer de source.
2. **Tester la connexion** utilise d’abord la saisie non vide, sinon la clé active. Le test appelle uniquement [GET /key](https://openrouter.ai/docs/api/api-reference/api-keys/get-current-key). Il ne prouve ni la disponibilité d’un modèle ni celle du fournisseur. **Afficher la saisie** concerne uniquement le brouillon. **Enregistrer la clé** utilise [DPAPI CurrentUser](https://learn.microsoft.com/dotnet/api/system.security.cryptography.dataprotectionscope) pour le compte Windows courant. Le remplacement et la suppression demandent confirmation.
3. Si la clé est illisible, conservez `router.dpapi` et vérifiez le profil Windows d’origine. Revenez dans ce profil ou faites révoquer et remplacer la clé par un opérateur habilité. Une erreur DPAPI laisse le fichier en place. Les tampons modifiables sont nettoyés au mieux. Les chaînes .NET et le presse-papiers peuvent subsister.
4. Le diagnostic facultatif `Diagnostic-OpenRouter.cmd` ou `Diagnostic-OpenRouter.ps1` utilise le réseau. Le script accepte `-Anonymous` sans clé et `-AppPath` pour un exécutable différent. La simulation locale n’en a pas besoin.

### Fournisseur, confidentialité et facturation

1. Dans **OpenRouter**, renseignez un seul identifiant validé. Consultez les [capacités par fournisseur pour Images](https://openrouter.ai/docs/guides/overview/multimodal/image-generation) ou [les endpoints du modèle Chat](https://openrouter.ai/docs/api/api-reference/endpoints/list-endpoints). FAMY vérifie le `provider_tag` Images ou le `tag` Chat avant l’envoi. Un identifiant de base peut couvrir plusieurs régions ou variantes. Pour une région imposée, vérifiez l’identifiant complet et les restrictions du compte. Le routage envoie uniquement cet identifiant dans `provider.only`, avec `allow_fallbacks: false`. Aucun autre fournisseur n’est choisi en cas d’indisponibilité.
2. Dans **Modèles IA**, actualisez le catalogue puis choisissez le modèle. **Styles et prompts** permet une dérogation par style. FAMY utilise [Images](https://openrouter.ai/docs/api/api-reference/images/generate-an-image) quand l’édition par référence est annoncée, sinon [Chat Completions](https://openrouter.ai/docs/api/api-reference/chat/send-chat-completion-request) pour les modèles compatibles. La photo transmise est le rendu JPEG normalisé, accompagné du prompt. Seules les réponses en ligne JPEG et PNG sont décodées. Aucune URL distante de résultat n’est suivie.
3. Le [routage OpenRouter](https://openrouter.ai/docs/guides/routing/provider-selection) reçoit toujours `data_collection: "deny"`. Ce filtre exclut notamment les endpoints qui entraînent leurs modèles sur les données. Une rétention reste possible. **Exiger le routage ZDR** ajoute `zdr: true`, activé par défaut pour une nouvelle installation. Les exigences ZDR du compte ou du guardrail restent applicables même si la case est décochée.
4. Pour une politique stricte, exigez ZDR sur le compte ou le guardrail de la clé, sélectionnez **ZDR only** et excluez **Safety Retention** pour Google et les autres fournisseurs. Vérifiez les éventuelles clés BYOK, désactivez la journalisation facultative des prompts, le partage et les intégrations de traces non nécessaires. Consultez les [limites ZDR](https://openrouter.ai/docs/guides/features/zdr) et les [règles de collecte](https://openrouter.ai/docs/guides/privacy/data-collection). Les caches en mémoire, métadonnées techniques, obligations légales et exceptions de sécurité excluent une promesse absolue de non-conservation. FAMY ne vérifie pas les paramètres du compte.
5. Désactivez la simulation et enregistrez. **Lancer** et **Régénérer** démarrent directement. Chaque demande réelle peut être facturée. Le **Comparateur** envoie successivement le même portrait et le même prompt à deux à quatre modèles. Chaque envoi peut être facturé. Le traitement s’arrête en cas d’erreur. L’annulation locale d’une demande réelle requiert une confirmation et ne garantit pas l’arrêt chez le fournisseur. En cas de délai, d’échec après soumission ou d’annulation, consultez l’activité OpenRouter avant de relancer. Aucune génération n’est réessayée automatiquement.
6. L’historique conserve l’identifiant technique lorsqu’il est disponible. La recherche facultative du [coût de la génération](https://openrouter.ai/docs/api/api-reference/generations/get-generation) est indépendante de l’affichage. Un coût indisponible ne signifie pas que l’envoi était gratuit. En cas d’avertissement de conservation ou d’historique, exportez le résultat avant de terminer la session.

**Migration** — l’ancien fournisseur adultes seul est conservé avec sa politique adulte. Si le même fournisseur figurait dans les deux champs, ZDR est exigé. Deux identifiants distincts, un ancien fournisseur mineurs seul ou une valeur invalide imposent de choisir à nouveau le fournisseur. Une génération réelle reste bloquée sans choix valide. Le format versionné est écrit lors de l’enregistrement des réglages.

### Stockage et récupération

Les données du compte se trouvent dans `%LOCALAPPDATA%\FAMY AI\Data`. Seule la clé enregistrée bénéficie de DPAPI. Protégez ce dossier, les sauvegardes, les exports, les originaux et la file d’impression avec les contrôles Windows.

- **Terminer la session** conserve les fichiers sur disque. Le suivi `inbox.json` contient des noms de captures, des dates, des tailles et des empreintes. L’historique contient jusqu’à 300 entrées de suivi, sans photo ni prompt. **Effacer l’historique** vide uniquement cet historique local.
- **0 jour** désactive les nouvelles copies et la purge automatique. Les copies existantes restent en place. De 1 à 365 jours, les résultats réels sont copiés sous `Photos\FAMY-copy-<identifiant>.jpg`. FAMY vérifie leur âge à la première surveillance, environ chaque heure et après enregistrement des réglages. **Supprimer les copies gérées** exige une confirmation et cible ces fichiers. Les anciens noms `FAMY-<identifiant>.jpg` pouvaient aussi désigner des exports. Ils restent à examiner manuellement, même après purge. Un verrou ou une redirection de dossier peut empêcher une suppression.
- Si l’enregistrement de la file échoue, la réception continue en mémoire avec un avertissement. Une lecture invalide de l’historique ou de la file entraîne un avertissement et, si possible, la mise à part du fichier en `.invalid`. Ces fichiers peuvent contenir des métadonnées personnelles. En cas d’accès refusé, corrigez les droits ou l’espace disponible puis relancez. Des fichiers temporaires peuvent subsister après un arrêt brutal.
- Des réglages de sécurité illisibles, incohérents ou manquants après création du marqueur `settings.required` bloquent le démarrage. Fermez FAMY, mettez le poste hors service et conservez une sauvegarde privée du dossier complet. Restaurez un `settings.json` fiable du même poste. Sans sauvegarde ou en cas de code perdu, un administrateur Windows habilité peut provisionner un nouveau profil Windows dédié. Reconfigurez et testez le code, le kiosque, le fournisseur et la clé avant de rouvrir la borne. Aucun code de secours n’est prévu.
- Une mise à jour ou une désinstallation laisse le dossier `Data`, les originaux et les exports sur le poste. La désinstallation ne révoque pas les clés et n’efface pas l’activité OpenRouter.

La langue de l’accueil est enregistrée dans `language.txt` et prime sur `FAMY_LANGUAGE` (`fr` ou `en`). L’application lit les variables du processus. Le fichier `.env.example` les documente. Les données de session, sorties de compilation, `.verification` et `demos` sont exclus du suivi Git.

## Code source et vérification

- `Booth.cs`, `DesktopUi.cs` et `Theme.xaml` portent le parcours client et le thème WPF.
- `Operator.cs` gère les réglages, l’historique et la comparaison de modèles.
- `BoothServices.cs` gère les captures LumaBooth et l’impression. `PhotoCore.cs` gère les images, le stockage et le client OpenRouter.
- `Localization.cs` porte le texte de l’application et de l’installateur. `modes.json` contient les noms et descriptions bilingues, les visuels et les prompts.
- `Setup.cs` construit l’installateur à partir de la sortie portable. `Validation.cs` contient les vérifications intégrées.

Les vérifications Windows ci-dessous utilisent les illustrations publiques et des données synthétiques dans des dossiers neufs. Le transport OpenRouter réel est remplacé et la variable de clé du poste est ignorée. La seconde étape réutilise la sortie réussie de la première pour contrôler le redémarrage. Le code de sortie 2 indique un dossier de test non admissible. L’impression virtuelle nécessite **Microsoft Print to PDF**. Les essais laissent leurs sorties dans `.verification`.

Avant un événement, vérifiez sur le poste cible les captures réelles LumaBooth, la configuration du fournisseur, le coût d’un essai explicitement autorisé, l’inactivité, les dialogues des pilotes et les tirages physiques. Contrôlez séparément la création des raccourcis, la mise à jour et la désinstallation dans un profil Windows de test.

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

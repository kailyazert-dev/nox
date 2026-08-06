# Android — build et déploiement sur téléphone physique

> Lire ce fichier dès qu'une tâche touche la cible `net10.0-android`, `Directory.Build.props`,
> ou l'ajout d'un package NuGet.

## Chemins du SDK (à réutiliser partout)

Le JDK et le SDK Android vivent **hors du repo**, à des emplacements qui ne sont pas ceux par
défaut de MAUI. Toute commande Android doit donc les passer explicitement :

```
-p:AndroidSdkDirectory="C:\Android\Sdk" -p:JavaSdkDirectory="C:\Android\Jdk"
```

Ce fragment est appelé **`$SDKARGS`** dans le reste de ce document. Les variables
d'environnement utilisateur `ANDROID_HOME` / `JAVA_HOME` pointent au même endroit (pour `adb` et
l'outillage), mais elles ne suffisent pas à MSBuild : les deux `-p:` restent obligatoires.

| Rôle | Chemin |
|---|---|
| JDK | `C:\Android\Jdk` |
| SDK Android | `C:\Android\Sdk` |
| Sortie de build Android | `C:\Android\Build` |
| `adb` | `C:\Android\Sdk\platform-tools\adb.exe` |
| App id | `com.companyname.nox` |

## Pourquoi la sortie de build est redirigée — ne pas défaire

Le projet est dans un dossier synchronisé OneDrive. OneDrive verrouille des fichiers en plein
build et fait planter la compilation Android
(`error XARDF7024: Access to the path '...\obj\...' is denied`).

`Directory.Build.props` corrige ça en **deux points liés** :

1. `BaseIntermediateOutputPath` / `BaseOutputPath` redirigent le build Android vers
   `C:\Android\Build`, hors de OneDrive.
2. Effet de bord de cette redirection : les dossiers locaux `obj\` / `bin\` ne sont plus exclus
   automatiquement des globs de fichiers, donc des fichiers générés par les builds
   Windows/iOS/MacCatalyst sont ramassés au passage et provoquent des erreurs `MAUIX2000` /
   `CS0579` (attribut dupliqué). La ligne `DefaultItemExcludes` du même fichier réexclut
   `obj\**` / `bin\**` pour la cible Android.

**Ne retirer ni la redirection ni la ligne `DefaultItemExcludes`** : elles résolvent deux
problèmes enchaînés, et supprimer l'une casse le build Android. Tout ce mécanisme deviendrait
inutile si le projet sortait un jour de OneDrive.

## Ajout d'un package NuGet

Ajouter une `PackageReference` **exige un restore Android explicite** avant que le build Android
ne voie le package — sinon le fichier d'assets sous `C:\Android\Build` reste périmé :

```powershell
dotnet build -t:Restore -f net10.0-android $SDKARGS
```

(`dotnet restore` n'accepte pas `-f` ; il faut passer par la cible `-t:Restore`.)

## Déploiement (à chaque fois)

```powershell
# 1. Vérifier que le téléphone est détecté — statut "device", pas "unauthorized"
& "C:\Android\Sdk\platform-tools\adb.exe" devices

# 2. Compiler, installer et lancer sur le téléphone en une étape
cd "C:\Users\TMAar\OneDrive - NOTOS\Bureau\Kyle\IA\Nox"
dotnet build -t:Run -f net10.0-android $SDKARGS
```

`-t:Run` compile, installe l'APK et démarre l'application.

## En cas d'échec

- **`NETSDK1004: project.assets.json introuvable`** (typiquement après avoir nettoyé
  `C:\Android\Build`) : lancer d'abord le restore vers le nouveau chemin
  (`dotnet build -t:Restore -f net10.0-android $SDKARGS`), puis relancer le déploiement.
- **`MAUIX2000` / `CS0579` (attribut dupliqué)** référençant
  `obj\Debug\net10.0-windows...` ou `net10.0-maccatalyst...` : soit la ligne
  `DefaultItemExcludes` de `Directory.Build.props` a disparu, soit le `obj\` local contient des
  artefacts d'une autre plateforme. Vérifier la ligne, puis
  `Remove-Item -Recurse -Force C:\Android\Build`, restore, rebuild.
- **Les données sont propres à chaque appareil** : après installation sur le téléphone, il faut
  reconfigurer la clé API OpenAI (Réglages → Modèle → Ajouter une clé) et, le cas échéant, le
  compte Gmail (Réglages → Application). Rien de ce qui est stocké côté bureau ne suit — ni les
  clés, ni l'historique, ni la base de connaissances, qui doit être ré-ingérée par appareil
  (Réglages → Documents).

## Installation initiale (déjà faite sur la machine actuelle)

```powershell
# Installer le JDK + le SDK Android à des chemins fixes hors de OneDrive
dotnet build -t:InstallAndroidDependencies -f net10.0-android -p:AcceptAndroidSDKLicenses=True $SDKARGS

# Persister les chemins pour que adb et l'outillage trouvent le SDK
[Environment]::SetEnvironmentVariable("ANDROID_HOME", "C:\Android\Sdk", "User")
[Environment]::SetEnvironmentVariable("JAVA_HOME", "C:\Android\Jdk", "User")
```

Côté téléphone : **Paramètres → À propos du téléphone**, taper 7× sur **Numéro de build** pour
débloquer les options développeur, puis activer le **débogage USB**. Brancher en USB, choisir le
mode **Transfert de fichiers**, et accepter l'invite **Autoriser le débogage USB ?**.

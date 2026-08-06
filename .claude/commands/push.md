---
description: add + commit + push tout le travail en cours
argument-hint: [message de commit (optionnel)]
allowed-tools: Bash(git status:*), Bash(git diff:*), Bash(git add:*), Bash(git commit:*), Bash(git push:*), Bash(git branch:*), Bash(git switch:*), Bash(git log:*)
---

Routine de publication du travail en cours.

Message de commit fourni par l'utilisateur : $ARGUMENTS

Étapes :

1. `git status --short` — s'il n'y a **rien** à commiter, dis-le et arrête-toi ici,
   ne fais pas de commit vide.
2. Se placer sur la branche `develop` **avant** de commiter (sinon le commit part
   sur la branche courante) :
   - `git branch --list develop` pour savoir si elle existe ;
   - si oui : `git switch develop` ;
   - si non : `git switch -c develop` (créée depuis la branche courante).

   Les modifications non commitées suivent le changement de branche, rien n'est perdu.
   Si git refuse de basculer (un fichier modifié serait écrasé par la branche cible),
   **arrête-toi** et explique — ne force pas avec `--discard-changes`.
3. `git add .`
4. Déterminer le message :
   - si `$ARGUMENTS` n'est pas vide, l'utiliser tel quel ;
   - sinon, lire `git diff --cached --stat` puis `git diff --cached` et rédiger un
     message court en français décrivant *ce que* le changement fait et *pourquoi*,
     pas la liste des fichiers touchés.
5. `git commit` avec ce message, en terminant par :

   ```
   Co-Authored-By: Claude Opus 5 (1M context) <noreply@anthropic.com>
   ```

   Utiliser un heredoc pour le message multi-ligne.
6. `git push`. Si `develop` n'a pas encore d'upstream (branche fraîchement créée),
   utiliser `git push -u origin develop`.
7. Résumer en une ligne : le message de commit retenu, et si `develop` vient d'être
   créée, le dire explicitement.

Si une étape échoue (conflit, rejet du push, hook pre-commit), **arrête-toi**,
explique l'erreur simplement et propose la correction — ne contourne jamais un
hook avec `--no-verify` et ne force jamais le push.

# Spike DynamoDB : rapport de mesures (2026-12-02)

Spike jetable : worktree detache en dehors du repo (supprime a la fin), commit de base `fab3c69`, aucun fichier suivi
modifie dans le checkout principal. SDK : `AWSSDK.DynamoDBv2` **4.1.0.4** (derniere 4.x stable, tire `AWSSDK.Core`
4.1.x, `AWSSDK.Extensions.Numerics`, `System.IO.Hashing`). Publication identique a `publish.ps1` (self-contained,
win-x64, ReadyToRun composite). Le seul code ajoute : une classe statique `DynamoSpike.ListTablesAsync` qui cree
`AmazonDynamoDBClient` dans la methode (aucun champ, ctor ou initialiseur statique). Machine : 16 coeurs, Windows 11.

## Recommandation

**GO sur le cout de demarrage.** Regression mediane +4 a +5 ms (bruit de mesure : +-25 ms entre series d'un meme build),
sous le seuil de blocage de 15 ms, et aucun assembly AWSSDK charge avant la premiere frame. Reserves : voir "Surprises"
(endpoint `localhost`, IMDS) et ce qui n'a pas pu etre verifie. Le seuil de blocage etait : mediane > ~15 ms ou un
assembly AWSSDK a la premiere frame.

## 1. Taille ajoutee

| Element | Base | Spike | Delta |
| --- | --- | --- | --- |
| Dossier publie (octets) | 226 250 494 | 233 233 280 | **+6,98 Mo** |
| `DbExplorer.r2r.dll` (image composite) | 129 208 320 | 133 763 072 | **+4,55 Mo** (+3,5 %) |
| `AWSSDK.Core.dll` (IL + stub R2R) | - | 1 105 920 | +1,11 Mo |
| `AWSSDK.DynamoDBv2.dll` | - | 1 204 224 | +1,20 Mo |
| `AWSSDK.Extensions.Numerics.dll` | - | 40 960 | +0,04 Mo |
| `System.IO.Hashing.dll` | - | 69 632 | +0,07 Mo |

Le SDK est bien compile dans le composite (c'est lui qui grossit de 4,55 Mo). Le premier lancement apres mise a jour
(recompilation du composite, scan Defender) n'a pas ete mesure ; le composite est de toute facon reconstruit a chaque release.

## 2. Demarrage (`measure-startup.ps1 -Runs 12`, 3 series entrelacees par build, 11 lancements chauds chacune)

Medianes par serie (ms), build base / spike :

| Serie | Fenetre visible | Premiere frame | Interactif |
| --- | --- | --- | --- |
| 1 | 332 / 346 | 366 / 398 | 381 / 409 |
| 2 | 358 / 348 | 393 / 384 | 410 / 399 |
| 3 | 341 / 339 | 380 / 375 | 402 / 390 |
| **Mediane des series** | **341 / 346 (+5)** | **380 / 384 (+4)** | 402 / 399 (-3) |

Memoire (working set median) : 114,7 -> 115,3 / 112,9 -> 114,2 / 114,4 -> 113,4 Mo (bruit). Le script **n'echoue pas** :
j'ai etendu sa regex `$heavy` (ligne 134) avec `|AWSSDK\.` **dans le worktree uniquement** ; une trace directe du build
spike montre 41 assemblies a la premiere frame et a "interactive", aucun AWSSDK. Nombre de methodes JIT a la premiere
frame : 490 (build spike, trace unique). A faire dans la vraie implementation : ajouter `AWSSDK\.` a la regex du script.

## 3. Cout du premier appel (DynamoDB Local 3.3.2, Docker, `-inMemory`, `127.0.0.1:8000`)

Harness console, identifiants statiques `local`/`local`, `ServiceURL` + `AuthenticationRegion` explicites, aucune chaine
de credentials. Publie en self-contained, ReadyToRun **non composite** (pas la meme chose que l'app : l'image composite
peut faire mieux ou pire) et en IL pur (JIT). Valeurs typiques de 3 lancements a froid (stables a +-5 %).

| Etape | R2R : ms (methodes JIT) | JIT pur : ms (methodes JIT) |
| --- | --- | --- |
| Demarrage processus -> `Main` | ~55 | ~60 |
| `new AmazonDynamoDBClient(creds, cfg)` | 29 (70) | 48 (497) |
| `ListTables` #1 / #2 | **75 (~450)** / 4 (28) | 118 (1193) / 4 (34) |
| `CreateTable` #1 / #2 | 8 (18) / 3,5 (11) | 14 (192) / 4 (13) |
| `PutItem` #1 / #2 | 4 (12) / 2 (0) | 8 (100) / 2 (0) |
| `Scan` Limit 25 #1 / #2 | 7 (14) / 5 (0) | 11 (94) / 5 (0) |
| `ExecuteStatement` (SELECT, Limit 25) #1 / #2 | 10 (23) / 8 (0) | 11 (62) / 8 (0) |
| `DescribeTable` #1 / #2 | 4 (12) / 2 (0) | 5 (44) / 1,5 (0) |
| `Document.FromAttributeMap` + `ToJson` #1 / #2 | 3 (6) / 0 | 8 (162) / 0 |

Premier `ListTables` de bout en bout (hors demarrage du runtime) : **~105 ms en R2R**, ~165 ms en JIT. Les appels suivants
coutent 2 a 8 ms (boucle locale). 45 assemblies charges a la fin du harness (dont `AWSSDK.Core`, `AWSSDK.DynamoDBv2`,
`System.IO.Hashing`, `System.Net.Http`, `System.Diagnostics.Process` ...). `Document`/`ToJson` ne charge aucun assembly de plus.
Pagination PartiQL : 3 pages de 25/25/10 sur 60 items avec `NextToken` (152 caracteres).

## 4. Credentials et region (SDK v4)

Chaine par defaut (docs + code `FallbackCredentialsFactory`) : identifiants explicites sur le client, variables
`AWS_ACCESS_KEY_ID`..., web identity, profil (`AWSConfigs.AWSProfileName`, `AWS_PROFILE`, `[default]`), conteneur, **IMDS EC2 en dernier**.
Mesure sur cette machine (HOME/config redirige vers des fichiers vides, `ServiceURL` vers un port local ferme, donc rien
d'envoye ; l'erreur "Failed to resolve AWS credentials" confirme qu'aucun credential reel n'a ete trouve) :

| Cas | Duree |
| --- | --- |
| `new AmazonDynamoDBClient()` sans region ni creds | **~865 ms**, puis `No RegionEndpoint or ServiceURL configured` (sonde IMDS pour la region) |
| Client avec `ServiceURL`, 1er appel sans creds | **~840 ms** puis erreur ; **chaque appel suivant ~1,54 s** (l'echec n'est pas mis en cache) |
| Idem avec `AWS_EC2_METADATA_DISABLED=true` | 18 ms (erreur immediate) |

Evitable : `BasicAWSCredentials` explicite, ou resolution de profil par nous (`CredentialProfileStoreChain`), plus region
explicite, ne touchent jamais IMDS (mesure : 75 ms pour le premier appel, voir section 3). Ne jamais appeler le ctor sans argument.

Paquets supplementaires (taille IL, 4.x, en plus de Core + DynamoDBv2) : profils SSO = `AWSSDK.SSO` 58 Ko + `AWSSDK.SSOOIDC` 82 Ko
(4.1.0.4) ; assume-role = `AWSSDK.SecurityToken` 4.1.2, 145 Ko ; `aws login` (console credentials) = `AWSSDK.Signin` 4.1.1.1, 150 Ko.
Total ~435 Ko IL (~0,9 Mo une fois en composite). Sans eux, l'echec est une exception a l'execution. Le SDK ne lance
pas le navigateur : il lit le cache de token laisse par `aws sso login`.

## 5. PartiQL (DynamoDB Local 3.3.2 + docs AWS)

| Sujet | Constat |
| --- | --- |
| `SELECT` sans condition PK | Scan complet (docs) ; Local l'accepte aussi. Condition PK par egalite/`IN` = Query |
| `ORDER BY` | Exige un `WHERE` ; seulement sur un attribut de cle, avec PK en egalite (`ORDER BY sk DESC` OK ; `ORDER BY name` et sans `WHERE` rejetes) |
| Agregats | **Aucun** : `COUNT(*)`, `SUM`, `GROUP BY`, `DISTINCT` rejetes ; pas de `JOIN` (une table ou un index) |
| `LIMIT` | Pas de clause texte (`Unsupported clause: LIMIT`) ; parametre `Limit` de la requete = nombre d'items **evalues**, pas retournes |
| Pagination | `NextToken` ; une page peut etre vide ou courte avec `NextToken` present (limite 1 Mo) ; fin = `NextToken` absent |
| `UPDATE` / `DELETE` | Cle primaire **complete** obligatoire (PK seule sur table PK+SK rejetee), un item a la fois ; `DELETE` d'une cle absente = succes 0 item ; `UPDATE` sans correspondance = `ConditionalCheckFailedException` |
| Instructions | `SELECT`, `INSERT` (doublon rejete), `UPDATE`, `DELETE`, parametres `?`, transactions et batch ; fonctions : `EXISTS`, `ATTRIBUTE_TYPE`, `BEGINS_WITH`, `CONTAINS`, `MISSING`, `SIZE` (mon essai `size(name)` en projection est rejete par Local) |
| Local vs reel | Docs : Local ignorait `Limit` d'`ExecuteStatement` ; la 3.3.2 l'applique (5 items rendus). Tables insensibles a la casse, debit ignore, scans sequentiels, pas de PITR/tags, taille d'index calculee sur l'item entier, pas de `TransactionConflictException`, pas de regions/comptes distincts |

## 6. Mapping AttributeValue -> grille

- **Piege v4** : les collections (`SS`, `NS`, `BS`, `L`, `AttributeDefinitions`, `KeySchema`...) sont `null` par defaut ;
  un initialiseur `{ ... }` plante (analyseur AWSSDK2000). Tester `IsLSet`/`IsMSet`/`IsBOOLSet` ou `!= null`.
- `N` est une chaine. 38 chiffres entiers : `decimal.TryParse` **echoue** (limite ~28 chiffres) ; `BigInteger` passe ;
  exposant `1E+125` : `decimal` echoue, `double` OK. 37 decimales : `decimal` arrondit silencieusement a 28 (0,1234567890123456789012345678901234567 -> 0,1234567890123456789012345679). Afficher `N` tel quel (texte) dans la grille.
- `SS`/`NS`/`BS` listes de chaines/octets ; `B` flux `MemoryStream` ; `M` dictionnaire ; `L` liste ; `NULL` et `BOOL` (nullables, `IsBOOLSet`).
- `Document.FromAttributeMap(item).ToJson()` marche (sets en tableaux, `B` en base64, nombres 38 chiffres preserves) et coute
  3 ms (R2R) / 8 ms (JIT) au premier appel, aucun assembly en plus. Le JSON des gros nombres est un nombre litteral non quote.

## Surprises

1. `http://localhost:8000` ajoute **~2,1 s** au premier appel : `[::1]` met 2,04 s a repondre via le port-forward de Docker
   Desktop (`127.0.0.1` : 0,6 ms). Pas un cout du SDK ; a documenter pour les utilisateurs qui saisissent `localhost`.
2. L'echec de credentials est rejoue a chaque appel (~1,5 s) sans IMDS desactive.
3. Le premier `ListTables` JIT-e encore ~450 methodes meme en R2R (generiques/lambdas non pre-compiles).

## Non verifie

- Flux SSO / assume-role reel (necessite le compte AWS de l'utilisateur). A tester avec son profil : (a) `aws sso login`
  puis `ListTables` via `CredentialProfileStoreChain` avec `AWSSDK.SSO`/`SSOOIDC` ; (b) token expire : message d'erreur et latence ;
  (c) profil `role_arn` + `source_profile` avec `AWSSDK.SecurityToken` ; (d) region absente du profil ; (e) coherence avec `aws login`.
- Comportement reel de DynamoDB (limite 1 Mo, `Limit`, latences reseau, throttling, index, `ReturnConsumedCapacity`) : aucun appel reseau externe.
- Le cout avec l'image composite et un appel depuis l'app reelle (harness non composite) ; premier lancement apres mise a jour (Defender).
- Plusieurs milliers d'items / gros items (grille, memoire), tables avec index secondaires dans Local.

## Nettoyage

Conteneur `dbxs-ddb-spike` et image `amazon/dynamodb-local` supprimes, worktree retire et elague, dossiers temporaires
(`dbxpub`, `dbxs-empty`, `dbxs-sizes`) supprimes. Ce fichier est le seul changement du checkout (non suivi, non commite).

## Test SSO reel (profil n2f-dev)

Test du 2026-12-02, lecture seule, profil `n2f-dev` uniquement (jamais un autre profil), apres `aws sso login` fait par
l'utilisateur. Appels AWS : `ListTables` (plusieurs fois) et un seul `DescribeTable` sur une table, rien d'autre (ni STS,
ni Scan/Query/Get/Execute, ni ecriture). Harness console jetable hors du repo (supprime), build Release **framework-dependent,
IL + JIT** (pas ReadyToRun : les valeurs R2R/composite de l'app seront un peu meilleures sur le code SDK, pas sur le reseau).
Aucun credential ni token n'a ete affiche ni ecrit ; le cache `~/.aws/sso/cache` n'a pas ete lu par moi (seul le SDK le lit ;
les dates de modification de ses fichiers n'ont pas change entre les runs). `AWS_EC2_METADATA_DISABLED` non defini sauf mention.

### Forme du profil (masquee)

`[profile n2f-dev]` : `sso_session` (renvoie a un bloc `[sso-session ...]`), `sso_account_id` (12 chiffres, masque),
`sso_role_name` (masque), `region = eu-west-3`. Le bloc `[sso-session]` : `sso_start_url` (masque), `sso_region = eu-west-3`,
`sso_registration_scopes = sso:account:access`. Pas de `role_arn`, pas de `source_profile`, pas de `credential_process`.
Aucun autre profil du fichier n'a de `role_arn` (7 sections de profil au total).

### (a) Resolution explicite du profil et `ListTables`

Code : `CredentialProfileStoreChain` ; `TryGetProfile("n2f-dev")` (region) puis `TryGetAWSCredentials("n2f-dev")` ; client
`new AmazonDynamoDBClient(creds, new AmazonDynamoDBConfig { RegionEndpoint = profile.Region })`. Pas de chaine par defaut.
**Ca marche** : le credential est un `SSOAWSCredentials`, `ListTables` rend 28 tables (1 page), `DescribeTable` OK (ACTIVE).

| Etape (processus froid, 5 a 8 lancements) | Duree |
| --- | --- |
| Demarrage processus -> `Main` | ~80-120 ms |
| `TryGetProfile` | 37-65 ms |
| `TryGetAWSCredentials` (lit la config, construit `SSOAWSCredentials`) | 31-83 ms |
| `GetCredentialsAsync` #1 seul (token SSO du cache -> `GetRoleCredentials`, 1 aller-retour reseau) | **546-662 ms** (890 ms au tout premier lancement) |
| `GetCredentialsAsync` #2 (meme processus) | 0 ms (cache memoire) |
| `new AmazonDynamoDBClient` | 2 ms |
| `ListTables` #1, credentials deja resolus (JIT) | 122-243 ms |
| `ListTables` #2 | 26-36 ms |
| `DescribeTable` #1 | 32-49 ms |
| **Froid de bout en bout** : chaine + credentials + ctor + `ListTables` #1 | **948-1230 ms** (3 lancements : 1230, 948, 955) |
| Idem avec `AWS_EC2_METADATA_DISABLED=true` | 964 / 955 ms : **identique, IMDS n'est jamais sonde** par la resolution explicite |

Lecture : premier appel ~1 s (dont ~0,6 s d'echange SSO et ~0,15-0,25 s de JIT SDK + TLS), suivants ~30 ms. Les credentials de
role recus expirent dans ~239 min ; le SDK les garde en memoire (`RefreshingAWSCredentials`) et doit les renouveler seul a
l'approche de l'expiration (non observe : la session de test est trop courte). **Aucun cache entre processus** pour les
credentials de role : chaque lancement refait `GetRoleCredentials` (~0,6 s). Dans dbExplorer le cout de connexion sera donc
~1 s a chaque ouverture, et il faut garder l'instance `AWSCredentials` pour toute la vie de la connexion.

**Paquets necessaires** (versions 4.1.0.4, tailles des DLL IL) : `AWSSDK.SSOOIDC` 84 648 o + `AWSSDK.SSO` 60 072 o, en plus de
`AWSSDK.Core` 1,11 Mo et `AWSSDK.DynamoDBv2` 1,20 Mo. `AWSSDK.SecurityToken` n'a **pas** ete necessaire (pas de `role_arn`).
Sans les paquets, l'echec est clair (nom de l'assembly), mais **leve en exception, a deux endroits, pas en `false`** :

- sans `AWSSDK.SSOOIDC` : `TryGetAWSCredentials` **leve** `System.InvalidOperationException: Assembly AWSSDK.SSOOIDC could not be
  found or loaded. This assembly must be available at runtime to use Amazon.Runtime.Internal.SSOServiceClientHelpers, AWSSDK.Core...`
  (interne : `FileNotFoundException`) ;
- avec `SSOOIDC` mais sans `AWSSDK.SSO` : `TryGetAWSCredentials` reussit, et c'est `GetCredentialsAsync` (donc le premier appel)
  qui leve la meme `InvalidOperationException` pour `AWSSDK.SSO`.

Les deux paquets sont donc obligatoires, et l'erreur n'apparait qu'a l'execution : un test doit exercer un profil SSO.

### (b) Token absent (cache SSO vide)

Methode sans toucher au vrai cache : copie de config dans un dossier temporaire (`AWS_CONFIG_FILE`,
`AWS_SHARED_CREDENTIALS_FILE` vide) avec le meme profil mais un `sso-session` **renomme** ; la cle du cache de token est derivee
du nom de session, donc le SDK cherche un fichier qui n'existe pas. (Rediriger `HOME`/`USERPROFILE` n'a pas ete essaye : le SDK
.NET resout le dossier utilisateur par l'API Windows, pas forcement par ces variables.)

| Mesure | Resultat |
| --- | --- |
| Exception | `Amazon.Runtime.AmazonClientException` (aucune exception interne) |
| Message exact | `No valid SSO Token could be found.` |
| Latence (`GetCredentialsAsync`) | 14-23 ms |
| Un appel DynamoDB ensuite | meme exception, meme message, 26-29 ms (echec non mis en cache, aucun reseau) |

Pas de navigateur lance, pas de reseau. **Non verifie** : un token present mais **expire** (le cas reel apres quelques heures) :
je ne peux pas le produire sans modifier ou lire le vrai cache. Le SDK doit tenter de rafraichir le token avec le refresh token
(session enregistree avec `sso_registration_scopes`) ; le texte exact quand le refresh echoue reste a observer.

Message propose pour dbExplorer (le type d'exception est generique : a detecter a l'etape "resolution des credentials", pas
seulement par le texte ; le texte `SSO Token` en secours) :
`AWS SSO session missing or expired for profile "n2f-dev". Run "aws sso login --profile n2f-dev" in a terminal, then retry.`
avec un bouton Retry et le texte brut du SDK en details.

### (c) Assume-role

Non applicable : `n2f-dev` n'a ni `role_arn` ni `source_profile`, et aucun autre profil du fichier n'a de `role_arn`.
`AWSSDK.SecurityToken` non teste.

### (d) Region absente du profil

Config copiee sans `region` : `TryGetProfile` rend `Region = null`, `TryGetAWSCredentials` reussit (la region SSO vient du bloc
`sso-session`). `new AmazonDynamoDBClient(creds)` sans region puis un appel : `AmazonClientException: No RegionEndpoint or
ServiceURL configured` apres **828 ms** (sonde IMDS de la region) ; avec `AWS_EC2_METADATA_DISABLED=true` : 8 ms. Region fixee
explicitement dans le harness (`eu-west-3`) : `ListTables` OK (729-769 ms, premier appel, creds + TLS compris).
Conclusion : la region doit etre un champ obligatoire de la connexion dbExplorer, pre-rempli depuis `profile.Region`, et passe
explicitement ; ne jamais laisser le SDK la deviner. `sso_region` (region du portail SSO) n'est **pas** la region DynamoDB.

### Comparaison avec le CLI

`aws dynamodb list-tables --profile n2f-dev --region eu-west-3` : 28 tables ; les trois premieres sont identiques a celles du SDK
(`n2jsoft-agile-metrics-paris-dev`, `n2jsoft-claude-routines-tool-paris-dev`, `n2jsoft-connectors-gateway-paris-dev`).

### Sous-points de "Open decisions" #1

| Sous-point | Etat |
| --- | --- |
| (a) `aws sso login` + `ListTables` via `CredentialProfileStoreChain` avec `AWSSDK.SSO`/`SSOOIDC` | **Verifie** |
| (b) token expire : texte et latence | **Partiel** : token absent verifie (message + latence) ; token present mais expire / refresh echoue : non verifie |
| (c) `role_arn` + `source_profile` avec `AWSSDK.SecurityToken` | **Non applicable** ici, non verifie |
| (d) profil sans region | **Verifie** |
| (e) coexistence avec `aws login` (`AWSSDK.Signin`) | **Non verifie** (profil non concerne) |

### Surprises pour la conception

1. `TryGetAWSCredentials` peut **lever** (assembly manquant) au lieu de rendre `false` : l'entourer d'un try/catch.
2. "No valid SSO Token could be found." est porte par une `AmazonClientException` generique : pas de type dedie.
3. Pas de cache de credentials entre processus : ~0,6 s d'echange SSO a chaque ouverture de connexion ; a faire hors du thread UI,
   avec annulation, affiche comme "Connecting..." (jamais au demarrage de l'app).
4. IMDS jamais sonde avec la resolution explicite, meme sans `AWS_EC2_METADATA_DISABLED` (mesure identique).
5. La region vient de `region` du profil, distincte de `sso_region` ; sans elle, ~0,8 s perdues puis erreur.
6. `ListTables` : 28 tables, 1 page ici ; prevoir la pagination par `LastEvaluatedTableName`.

Nettoyage : harness et configs temporaires (dans le scratchpad de session, hors repo) supprimes ; fichiers `~/.aws` non modifies ;
aucun fichier suivi du repo touche en dehors de ce rapport (modification non commitee).

## A faire : verification manuelle de l'assume-role (non faite)

Le code est livre et teste sans serveur (`DynamoDbCredentialTests`) ; l'appel STS reel n'a pas ete verifie. A cocher sur un
vrai compte, un controle apres l'autre (noter le resultat et la latence a cote) :

- [ ] 1. Profil avec `role_arn` + `source_profile` a cles statiques : connexion et lecture d'une table.
- [ ] 2. Meme profil, `source_profile` en SSO (`aws sso login` fait) : connexion et lecture.
- [ ] 3. Role ARN explicite dans la boite de connexion, avec des cles d'acces : connexion et lecture.
- [ ] 4. Refus par la trust policy du role : message `The role "..." could not be assumed: ...`, a l'etape des identifiants.
- [ ] 5. Source SSO expiree : message `aws sso login`, pas le message du role.
- [ ] 6. Latence du premier appel, profil avec region et profil sans region (region saisie dans la connexion) : aucun
  sondage IMDS (comparer aux 865 ms du point 5 des surprises).
- [ ] 7. Rafraichissement apres l'expiration d'une heure : laisser la connexion ouverte plus d'une heure, relire une table.
- [ ] 8. Profil avec `mfa_serial` : refus avec le message MFA, sans appel reseau.

# Optimisation des comportements

Configuration Unity de la branche `optimisation`.

## Utiliser la configuration retenue

Ouvrir `Assets/Scenes/Menu.unity`, puis lancer le mode Play. Le menu utilise les valeurs retenues par défaut. Le bouton **Par défaut** les restaure si une autre configuration a été chargée.

La même configuration est disponible dans `Configs/comportements_300_20261210.json` pour l'import/export. Le lancement direct de `Main.unity` continue d'utiliser les paramètres de l'inspecteur si aucune configuration de session n'est fournie.

| Paramètre | Valeur retenue |
| --- | --- |
| Robots | 6 |
| Opérateurs | 9 : 3 préparation cartons, 4 étagères, 2 expédition |
| Demande | Cadence nominale de 300 cartons/h, file non plafonnée |
| Polyvalence | Active |
| Enchaînement des missions | Actif, avec contrôle d'énergie et réserve de retour |
| Choix conjoint étagère–robot | Actif |
| Regroupement des prélèvements | Actif |
| Dégagement et recalcul périodique | Désactivés |
| Affectation des opérateurs | Anticipation actuelle conservée |
| Départ du chargeur | Possible à partir de 30 % |
| Sécurité robot–humain | Active |
| Graine par défaut | 37, modifiable pour les comparaisons |

## Changements inclus

- Instrumentation des distances, des missions, des arrêts, de l'attente des opérateurs et de la recharge.
- Enchaînement des missions et sélection conjointe de l'étagère et du robot.
- Continuité des demandes : un délai libère l'opérateur sans clôturer un prélèvement non effectué.
- Reprise de la navigation après levée d'un arrêt de sécurité et vérification de la proximité physique avant de déclarer une arrivée.
- Stratégies de circulation, d'affectation des opérateurs et de recharge comparées pendant les expériences. Les candidates non retenues restent désactivées dans la configuration par défaut.

## Résultats et limites

Le bilan détaillé est dans [BILAN_OPTIMISATION.txt](BILAN_OPTIMISATION.txt). Les gains proviennent de comparaisons propres à chaque campagne ; ils ne s'additionnent pas.

Le regroupement a donné, sur six graines de quinze minutes, 201,7 → 295,0 cartons/h et 48,42 → 29,76 m à vide/carton. Dans la dernière campagne de recharge, la configuration retenue a donné 294 cartons/h sur deux essais de trente minutes. Les durées, le stock initial prérempli et la variabilité de navigation ne démontrent ni une capacité durable à 300 cartons/h ni un optimum global.

La comparaison finale des effectifs à 300 cartons/h de demande donne 304,8 cartons/h avec 6 robots et 9 opérateurs, contre 234,0 avec 4 robots et 8 opérateurs. L'équipe 6 / 9 constitue le réglage de référence du menu. Les essais de charge à 450 et 600 cartons/h donnent respectivement 402,0 et 458,4 cartons expédiés/h en moyenne. À 600, le débit descend vers 387 cartons/h en seconde moitié pendant que le stock sur étagères baisse. Ces deux paliers servent à mesurer le débit sous charge.

La réaffectation d'un opérateur pendant l'attente de l'étagère a donné un gain moyen de débit de 10,1 % sur deux graines. La comparaison est exploratoire et la réaffectation reste une piste à confirmer.

Un accident humain a été compté dans un essai de regroupement. La décision expérimentale est de conserver ce comportement en gardant cette observation dans le bilan. L'implantation et les emplacements n'ont pas été optimisés. Le prefab `Cart` manquant connu reste une anomalie de scène distincte.

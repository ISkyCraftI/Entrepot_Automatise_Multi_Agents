# Optimisation des comportements

Branche : `antoine-optimisation`. Les modifications de cette branche ne changent pas `main`.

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

Un accident humain a été compté dans un essai de regroupement. La décision expérimentale est de conserver ce comportement en gardant cette observation dans le bilan. L'implantation et les emplacements n'ont pas été optimisés. Le prefab `Cart` manquant connu reste une anomalie de scène distincte.

# FvCad
Editor Progetti Impianti Fotovoltaici

## Aggiornamenti

All'avvio FV Cad controlla le release pubblicate su GitHub. Se è disponibile
una versione più recente, chiede conferma prima di procedere. La versione
Publish in un unico file scarica il pacchetto, ne verifica il SHA-256, copia la
nuova versione sul Desktop e la avvia. Solo dopo l'avvio viene eliminato
l'eseguibile precedente; se l'eliminazione non riesce, viene mostrato un avviso.
Il Desktop deve essere scrivibile e non deve contenere già il file della nuova
versione. Le versioni Debug e Release aprono la release per il download manuale.

La release deve contenere `FvCad-Publish-win-x64.zip`, con il solo file
`publish/FvCad - X.Y.Z.exe`, e il tag deve essere `vX.Y.Z` o `X.Y.Z`.

## Progetti

I progetti nuovi registrano la versione con cui sono stati creati e quella
dell'ultimo salvataggio, consultabili in **Dati → Dati Progetto**. I progetti
precedenti senza queste informazioni restano apribili se compatibili e la
versione originale è indicata come non registrata.

using System.Globalization;

namespace IISRivet;

internal static class Lang
{
    internal static readonly (string Code, string Name)[] Languages =
    [
        ("pt-PT", "Português (Portugal)"), ("en-US", "English"), ("es-ES", "Español"),
        ("fr-FR", "Français"), ("de-DE", "Deutsch"), ("it-IT", "Italiano")
    ];
    public static string Language { get; set; } = "en-US";
    public static CultureInfo Culture => CultureInfo.GetCultureInfo(Language);
    public static string T(string value)
    {
        var index = Array.FindIndex(Languages, language => language.Code == Language);
        if (index <= 0) return value;
        if (index > 1 && Extra.TryGetValue(value, out var choices) && choices[index - 2].Length > 0)
            return choices[index - 2];
        return EnglishText.GetValueOrDefault(value, value);
    }

    private static readonly Dictionary<string, string[]> Extra = """
        Remover publicação automática|Eliminar publicación automática|Supprimer le déploiement automatique|Automatische Bereitstellung entfernen|Rimuovi distribuzione automatica
        Copiar workflow .NET|Copiar workflow .NET|Copier le workflow .NET|.NET-Workflow kopieren|Copia workflow .NET
        Opções avançadas|Opciones avanzadas|Options avancées|Erweiterte Optionen|Opzioni avanzate
        Ligar repositório|Vincular repositorio|Connecter un dépôt|Repository verbinden|Collega repository
        Repositórios ligados|Repositorios vinculados|Dépôts connectés|Verbundene Repositorys|Repository collegati
        Atualizar credencial|Actualizar credencial|Mettre à jour le jeton|Zugangsdaten aktualisieren|Aggiorna credenziale
        Repositório (proprietário/repositório)|Repositorio (propietario/repositorio)|Dépôt (propriétaire/dépôt)|Repository (Inhaber/Repository)|Repository (proprietario/repository)
        Token GitHub|Token de GitHub|Jeton GitHub|GitHub-Token|Token GitHub
        Criar token no GitHub|Crear token en GitHub|Créer un jeton GitHub|GitHub-Token erstellen|Crea token GitHub
        Repositório|Repositorio|Dépôt|Repository|Repository
        Artefacto|Artefacto|Artefact|Artefakt|Artefatto
        Intervalo (minutos)|Intervalo (minutos)|Intervalle (minutes)|Intervall (Minuten)|Intervallo (minuti)
        URL de verificação (opcional)|URL de comprobación (opcional)|URL de vérification (facultative)|Prüf-URL (optional)|URL di verifica (facoltativo)
        Publicação automática|Publicación automática|Déploiement automatique|Automatische Bereitstellung|Distribuzione automatica
        Configurar publicação|Configurar publicación|Configurer le déploiement|Bereitstellung konfigurieren|Configura distribuzione
        Editar publicação|Editar publicación|Modifier le déploiement|Bereitstellung bearbeiten|Modifica distribuzione
        Publicar agora|Publicar ahora|Déployer maintenant|Jetzt bereitstellen|Distribuisci ora
        Reverter publicação|Revertir publicación|Annuler le déploiement|Bereitstellung zurücksetzen|Ripristina distribuzione
        Sem publicação configurada.|No hay publicación configurada.|Aucun déploiement configuré.|Keine Bereitstellung konfiguriert.|Nessuna distribuzione configurata.
        Pausado|En pausa|En pause|Pausiert|In pausa
        Publicação em curso…|Publicación en curso…|Déploiement en cours…|Bereitstellung läuft…|Distribuzione in corso…
        Versão ativa · {0}|Versión activa · {0}|Version active · {0}|Aktive Version · {0}|Versione attiva · {0}
        Histórico|Historial|Historique|Verlauf|Cronologia
        Publicado|Publicado|Déployé|Bereitgestellt|Distribuito
        A aguardar build|Esperando compilación|En attente de compilation|Warten auf den Build|In attesa della build
        Falha na build|Error de compilación|Échec de compilation|Build fehlgeschlagen|Build non riuscita
        Revertido|Revertido|Rétabli|Zurückgesetzt|Ripristinato
        Falha na publicação|Error de publicación|Échec du déploiement|Bereitstellung fehlgeschlagen|Distribuzione non riuscita
        Abrir IIS Rivet|Abrir IIS Rivet|Ouvrir IIS Rivet|IIS Rivet öffnen|Apri IIS Rivet
        Sair|Salir|Quitter|Beenden|Esci
        Ligue primeiro um repositório GitHub em Definições.|Vincula primero un repositorio GitHub en Configuración.|Connectez d’abord un dépôt GitHub dans Paramètres.|Verbinden Sie zuerst ein GitHub-Repository in den Einstellungen.|Collega prima un repository GitHub nelle Impostazioni.
        A tarefa de publicação não existe. Guarde novamente a configuração.|Falta la tarea de publicación. Guarda de nuevo la configuración.|La tâche de déploiement est manquante. Enregistrez à nouveau les paramètres.|Die Bereitstellungsaufgabe fehlt. Speichern Sie die Einstellungen erneut.|L’attività di distribuzione manca. Salva di nuovo le impostazioni.
        Demonstração|Demostración|Démo|Demo|Demo
        Minimizar|Minimizar|Réduire|Minimieren|Riduci a icona
        Maximizar ou restaurar|Maximizar o restaurar|Agrandir ou restaurer|Maximieren oder wiederherstellen|Ingrandisci o ripristina
        Fechar|Cerrar|Fermer|Schließen|Chiudi
        Fechar janela|Cerrar ventana|Fermer la fenêtre|Fenster schließen|Chiudi finestra
        Definições|Ajustes|Paramètres|Einstellungen|Impostazioni
        Sites|Sitios|Sites|Websites|Siti
        Application Pools|Grupos de aplicaciones|Pools d’applications|Anwendungspools|Pool di applicazioni
        Página atual|Página actual|Page actuelle|Aktuelle Seite|Pagina attuale
        Pesquisar|Buscar|Rechercher|Suchen|Cerca
        Pesquisar sites|Buscar sitios|Rechercher des sites|Websites suchen|Cerca siti
        Pesquisar pools|Buscar grupos|Rechercher des pools|Pools suchen|Cerca pool
        Atualizar|Actualizar|Actualiser|Aktualisieren|Aggiorna
        Novo site|Nuevo sitio|Nouveau site|Neue Website|Nuovo sito
        Novo pool|Nuevo grupo|Nouveau pool|Neuer Pool|Nuovo pool
        Nome|Nombre|Nom|Name|Nome
        Estado|Estado|État|Status|Stato
        Parar|Detener|Arrêter|Stoppen|Arresta
        Iniciar|Iniciar|Démarrer|Starten|Avvia
        Gerir|Administrar|Gérer|Verwalten|Gestisci
        Sem CLR|Sin CLR|Sans CLR|Ohne CLR|Senza CLR
        Sem resultados.|Sin resultados.|Aucun résultat.|Keine Ergebnisse.|Nessun risultato.
        Sem sites configurados.|No hay sitios configurados.|Aucun site configuré.|Keine Websites eingerichtet.|Nessun sito configurato.
        Sem application pools.|No hay grupos de aplicaciones.|Aucun pool d’applications.|Keine Anwendungspools.|Nessun pool di applicazioni.
        Tema|Tema|Thème|Design|Tema
        Aparência da interface|Apariencia de la interfaz|Apparence de l’interface|Darstellung der Oberfläche|Aspetto dell’interfaccia
        Idioma|Idioma|Langue|Sprache|Lingua
        Idioma da interface|Idioma de la interfaz|Langue de l’interface|Sprache der Oberfläche|Lingua dell’interfaccia
        Escuro|Oscuro|Sombre|Dunkel|Scuro
        Claro|Claro|Clair|Hell|Chiaro
        Cancelar|Cancelar|Annuler|Abbrechen|Annulla
        Confirmar|Confirmar|Confirmer|Bestätigen|Conferma
        Geral|General|Général|Allgemein|Generale
        Variáveis|Variables|Variables|Variablen|Variabili
        Sem application pool associado.|No hay un grupo de aplicaciones asociado.|Aucun pool d’applications associé.|Kein Anwendungspool zugeordnet.|Nessun pool di applicazioni associato.
        Nova variável|Nueva variable|Nouvelle variable|Neue Variable|Nuova variabile
        Copiar variáveis|Copiar variables|Copier les variables|Variablen kopieren|Copia variabili
        Site de destino|Sitio de destino|Site de destination|Zielwebsite|Sito di destinazione
        Variáveis a copiar|Variables que copiar|Variables à copier|Zu kopierende Variablen|Variabili da copiare
        Selecionar todas|Seleccionar todas|Tout sélectionner|Alle auswählen|Seleziona tutte
        Limpar seleção|Borrar selección|Effacer la sélection|Auswahl aufheben|Deseleziona tutto
        Copiar|Copiar|Copier|Kopieren|Copia
        Substituir variáveis com o mesmo nome|Reemplazar variables con el mismo nombre|Remplacer les variables du même nom|Gleichnamige Variablen ersetzen|Sostituisci le variabili con lo stesso nome
        O site selecionado usa o mesmo pool de origem.|El sitio seleccionado usa el mismo grupo de origen.|Le site sélectionné utilise le pool source.|Die gewählte Website verwendet den Quellpool.|Il sito selezionato usa il pool di origine.
        Selecione um site de destino.|Selecciona un sitio de destino.|Sélectionnez un site de destination.|Wählen Sie eine Zielwebsite aus.|Seleziona un sito di destinazione.
        Selecione pelo menos uma variável.|Selecciona al menos una variable.|Sélectionnez au moins une variable.|Wählen Sie mindestens eine Variable aus.|Seleziona almeno una variabile.
        A seleção contém nomes de variáveis duplicados.|La selección contiene nombres de variables duplicados.|La sélection contient des noms de variables en double.|Die Auswahl enthält doppelte Variablennamen.|La selezione contiene nomi di variabili duplicati.
        O destino mudou. Volte a selecionar o site.|El destino cambió. Vuelve a seleccionar el sitio.|La destination a changé. Sélectionnez de nouveau le site.|Das Ziel hat sich geändert. Wählen Sie die Website erneut aus.|La destinazione è cambiata. Seleziona di nuovo il sito.
        Não foi possível guardar as variáveis no pool de destino.|No se pudieron guardar las variables en el grupo de destino.|Impossible d’enregistrer les variables dans le pool de destination.|Die Variablen konnten im Zielpool nicht gespeichert werden.|Impossibile salvare le variabili nel pool di destinazione.
        {0} adicionadas, {1} substituídas e {2} mantidas em «{3}».|{0} añadidas, {1} reemplazadas y {2} conservadas en «{3}».|{0} ajoutées, {1} remplacées et {2} conservées dans «{3}».|{0} hinzugefügt, {1} ersetzt und {2} beibehalten in „{3}“.|{0} aggiunte, {1} sostituite e {2} mantenute in «{3}».
        Pool de destino reciclado.|Grupo de destino reciclado.|Pool de destination recyclé.|Zielpool recycelt.|Pool di destinazione riciclato.
        Sem variáveis.|Sin variables.|Aucune variable.|Keine Variablen.|Nessuna variabile.
        Editar variável|Editar variable|Modifier la variable|Variable bearbeiten|Modifica variabile
        Pool partilhado por {0} sites.|Grupo compartido por {0} sitios.|Pool partagé par {0} sites.|Pool wird von {0} Websites verwendet.|Pool condiviso da {0} siti.
        Variáveis guardadas em «{0}». Falha ao reciclar: {1}|Variables guardadas en «{0}». Error al reciclar: {1}|Variables enregistrées dans «{0}». Échec du recyclage : {1}|Variablen in „{0}“ gespeichert. Recycling fehlgeschlagen: {1}|Variabili salvate in «{0}». Riciclo non riuscito: {1}
        Configuração|Configuración|Configuration|Konfiguration|Configurazione
        Editar site|Editar sitio|Modifier le site|Website bearbeiten|Modifica sito
        Pasta física|Ruta física|Chemin physique|Physischer Pfad|Percorso fisico
        Application pool|Grupo de aplicaciones|Pool d’applications|Anwendungspool|Pool di applicazioni
        Arranque automático|Inicio automático|Démarrage automatique|Automatisch starten|Avvio automatico
        Sim|Sí|Oui|Ja|Sì
        Não|No|Non|Nein|No
        Adicionar binding|Añadir enlace|Ajouter une liaison|Bindung hinzufügen|Aggiungi associazione
        Editar binding|Editar enlace|Modifier la liaison|Bindung bearbeiten|Modifica associazione
        Bindings|Enlaces|Liaisons|Bindungen|Associazioni
        Binding|Enlace|Liaison|Bindung|Associazione
        Operações|Acciones|Actions|Aktionen|Azioni
        Parar site|Detener sitio|Arrêter le site|Website stoppen|Arresta sito
        Iniciar site|Iniciar sitio|Démarrer le site|Website starten|Avvia sito
        Parar «{0}»?|¿Detener «{0}»?|Arrêter « {0} » ?|„{0}“ stoppen?|Arrestare «{0}»?
        Remover site|Eliminar sitio|Supprimer le site|Website entfernen|Rimuovi sito
        Remova os crons do site antes de o remover.|Elimine los crons antes de eliminar el sitio.|Supprimez les crons avant de supprimer le site.|Entfernen Sie die Cronjobs vor der Website.|Rimuovi i cron prima di rimuovere il sito.
        Remover «{0}» do IIS? Os ficheiros e o application pool são mantidos.|¿Eliminar «{0}» de IIS? Se conservarán sus archivos y su grupo.|Supprimer « {0} » d’IIS ? Les fichiers et le pool seront conservés.|„{0}“ aus IIS entfernen? Dateien und Pool bleiben erhalten.|Rimuovere «{0}» da IIS? File e pool verranno mantenuti.
        Reciclagem automática|Reciclaje automático|Recyclage automatique|Automatische Wiederverwendung|Riciclo automatico
        Reciclar agora|Reciclar ahora|Recycler maintenant|Jetzt recyceln|Ricicla ora
        Reciclar application pool|Reciclar grupo|Recycler le pool|Anwendungspool recyceln|Ricicla pool
        Reciclar «{0}»? As aplicações deste pool são afetadas.|¿Reciclar «{0}»? Afectará a las aplicaciones de este grupo.|Recycler « {0} » ? Les applications de ce pool seront affectées.|„{0}“ recyceln? Anwendungen dieses Pools sind betroffen.|Riciclare «{0}»? L’operazione interessa le applicazioni del pool.
        Parar pool|Detener grupo|Arrêter le pool|Pool stoppen|Arresta pool
        Iniciar pool|Iniciar grupo|Démarrer le pool|Pool starten|Avvia pool
        Parar «{0}»? As aplicações deste pool são afetadas.|¿Detener «{0}»? Afectará a las aplicaciones de este grupo.|Arrêter « {0} » ? Les applications de ce pool seront affectées.|„{0}“ stoppen? Anwendungen dieses Pools sind betroffen.|Arrestare «{0}»? L’operazione interessa le applicazioni del pool.
        Pedidos HTTP|Solicitudes HTTP|Requêtes HTTP|HTTP-Anfragen|Richieste HTTP
        Novo cron|Nuevo cron|Nouveau cron|Neuer Cronjob|Nuovo cron
        Editar cron|Editar cron|Modifier le cron|Cronjob bearbeiten|Modifica cron
        Criar cron|Crear cron|Créer le cron|Cronjob erstellen|Crea cron
        Guardar cron|Guardar cron|Enregistrer le cron|Cronjob speichern|Salva cron
        Remover cron|Eliminar cron|Supprimer le cron|Cronjob entfernen|Rimuovi cron
        Sem crons neste site.|Sin crons en este sitio.|Aucun cron pour ce site.|Keine Cronjobs für diese Website.|Nessun cron per questo sito.
        Executar agora|Ejecutar ahora|Exécuter maintenant|Jetzt ausführen|Esegui ora
        Desativar|Desactivar|Désactiver|Deaktivieren|Disattiva
        Ativar|Activar|Activer|Aktivieren|Attiva
        Remover «{0}»?|¿Eliminar «{0}»?|Supprimer « {0} » ?|„{0}“ entfernen?|Rimuovere «{0}»?
        Próxima: {0:g}|Próxima: {0:g}|Suivante : {0:g}|Nächste: {0:g}|Prossima: {0:g}
        Última: {0:g} · {1}|Última: {0:g} · {1}|Dernière : {0:g} · {1}|Letzte: {0:g} · {1}|Ultima: {0:g} · {1}
        Em execução|En ejecución|En cours|Wird ausgeführt|In esecuzione
        Parado|Detenido|Arrêté|Gestoppt|Arrestato
        A iniciar|Iniciando|Démarrage|Wird gestartet|Avvio
        A parar|Deteniendo|Arrêt en cours|Wird gestoppt|Arresto
        Indisponível|No disponible|Indisponible|Nicht verfügbar|Non disponibile
        Definições avançadas|Ajustes avanzados|Paramètres avancés|Erweiterte Einstellungen|Impostazioni avanzate
        Todos os dias|Cada día|Tous les jours|Täglich|Ogni giorno
        Todas as semanas|Cada semana|Toutes les semaines|Wöchentlich|Ogni settimana
        A cada {0} min|Cada {0} min|Toutes les {0} min|Alle {0} Min.|Ogni {0} min
        Intervalo em minutos|Intervalo en minutos|Intervalle en minutes|Intervall in Minuten|Intervallo in minuti
        Hora local (HH:mm)|Hora local (HH:mm)|Heure locale (HH:mm)|Ortszeit (HH:mm)|Ora locale (HH:mm)
        Dia da semana|Día de la semana|Jour de la semaine|Wochentag|Giorno della settimana
        Intervalo (1 a 1440 minutos)|Intervalo (1 a 1440 minutos)|Intervalle (1 à 1440 minutes)|Intervall (1 bis 1440 Minuten)|Intervallo (da 1 a 1440 minuti)
        Executar como|Ejecutar como|Exécuter en tant que|Ausführen als|Esegui come
        Serviço Local (sem sessão)|Servicio local (sin iniciar sesión)|Service local (sans connexion)|Lokaler Dienst (ohne Anmeldung)|Servizio locale (senza accesso)
        Utilizador atual (com sessão iniciada)|Usuario actual (con sesión iniciada)|Utilisateur actuel (connecté)|Aktueller Benutzer (angemeldet)|Utente corrente (connesso)
        Método|Método|Méthode|Methode|Metodo
        Frequência|Frecuencia|Fréquence|Häufigkeit|Frequenza
        Usar token de variável de máquina|Usar token de una variable del equipo|Utiliser un jeton d’une variable machine|Token aus Systemvariable verwenden|Usa token da variabile di sistema
        Cabeçalho HTTP|Encabezado HTTP|En-tête HTTP|HTTP-Header|Intestazione HTTP
        Variável de ambiente de máquina|Variable de entorno del equipo|Variable d’environnement machine|Systemumgebungsvariable|Variabile d’ambiente di sistema
        Gerar um token novo ao guardar|Generar un token nuevo al guardar|Générer un nouveau jeton à l’enregistrement|Beim Speichern neues Token erzeugen|Genera un nuovo token al salvataggio
        Copiar para a variável do pool (opcional)|Copiar a la variable del grupo (opcional)|Copier dans la variable du pool (facultatif)|In Pool-Variable kopieren (optional)|Copia nella variabile del pool (facoltativo)
        Altere a aplicação raiz deste site.|Modifique la aplicación raíz del sitio.|Modifiez l’application racine du site.|Stammanwendung der Website bearbeiten.|Modifica l’applicazione radice del sito.
        Nome do site|Nombre del sitio|Nom du site|Name der Website|Nome del sito
        Criar pool dedicado com o nome do site|Crear grupo dedicado con el nombre del sitio|Créer un pool dédié au nom du site|Eigenen Pool mit Website-Namen erstellen|Crea un pool dedicato con il nome del sito
        (Pool atual)|(Grupo actual)|(Pool actuel)|(Aktueller Pool)|(Pool attuale)
        Iniciar automaticamente com o IIS|Iniciar automáticamente con IIS|Démarrer automatiquement avec IIS|Automatisch mit IIS starten|Avvia automaticamente con IIS
        Endereço IP|Dirección IP|Adresse IP|IP-Adresse|Indirizzo IP
        Porta HTTP|Puerto HTTP|Port HTTP|HTTP-Port|Porta HTTP
        Hostname (opcional)|Nombre de host (opcional)|Nom d’hôte (facultatif)|Hostname (optional)|Nome host (facoltativo)
        Criar site|Crear sitio|Créer le site|Website erstellen|Crea sito
        Guardar|Guardar|Enregistrer|Speichern|Salva
        Novo application pool|Nuevo grupo de aplicaciones|Nouveau pool d’applications|Neuer Anwendungspool|Nuovo pool di applicazioni
        O pool usa a identidade ApplicationPoolIdentity.|El grupo usa la identidad ApplicationPoolIdentity.|Le pool utilise l’identité ApplicationPoolIdentity.|Der Pool verwendet die Identität ApplicationPoolIdentity.|Il pool usa l’identità ApplicationPoolIdentity.
        Nome do application pool|Nombre del grupo de aplicaciones|Nom du pool d’applications|Name des Anwendungspools|Nome del pool di applicazioni
        Sem código gerido (ASP.NET Core e outros)|Sin código administrado (ASP.NET Core y otros)|Pas de code managé (ASP.NET Core et autres)|Kein verwalteter Code (ASP.NET Core und andere)|Nessun codice gestito (ASP.NET Core e altri)
        Criar pool|Crear grupo|Créer le pool|Pool erstellen|Crea pool
        Protocolo|Protocolo|Protocole|Protokoll|Protocollo
        Endereço IP (* para todos)|Dirección IP (* para todas)|Adresse IP (* pour toutes)|IP-Adresse (* für alle)|Indirizzo IP (* per tutti)
        Porta|Puerto|Port|Port|Porta
        Hostname (obrigatório com SNI)|Nombre de host (obligatorio con SNI)|Nom d’hôte (requis avec SNI)|Hostname (bei SNI erforderlich)|Nome host (obbligatorio con SNI)
        Certificado do computador local|Certificado del equipo local|Certificat de l’ordinateur local|Zertifikat des lokalen Computers|Certificato del computer locale
        Certificado do servidor remoto|Certificado del servidor remoto|Certificat du serveur distant|Zertifikat des Remoteservers|Certificato del server remoto
        Computador local|Equipo local|Ordinateur local|Lokaler Computer|Computer locale
        Servidor|Servidor|Serveur|Server|Server
        Usar SNI (Server Name Indication)|Usar SNI (Server Name Indication)|Utiliser SNI (Server Name Indication)|SNI (Server Name Indication) verwenden|Usa SNI (Server Name Indication)
        Remover binding|Eliminar enlace|Supprimer la liaison|Bindung entfernen|Rimuovi associazione
        Guardar binding|Guardar enlace|Enregistrer la liaison|Bindung speichern|Salva associazione
        Remover «{0}» de «{1}»?|¿Eliminar «{0}» de «{1}»?|Supprimer « {0} » de « {1} » ?|„{0}“ aus „{1}“ entfernen?|Rimuovere «{0}» da «{1}»?
        Valor|Valor|Valeur|Wert|Valore
        Mostrar valor|Mostrar valor|Afficher la valeur|Wert anzeigen|Mostra valore
        Remover variável|Eliminar variable|Supprimer la variable|Variable entfernen|Rimuovi variabile
        Guardar variável|Guardar variable|Enregistrer la variable|Variable speichern|Salva variabile
        Intervalo em minutos (0 desativa a reciclagem por intervalo)|Intervalo en minutos (0 desactiva el reciclaje por intervalo)|Intervalle en minutes (0 désactive le recyclage périodique)|Intervall in Minuten (0 deaktiviert die Wiederverwendung nach Zeit)|Intervallo in minuti (0 disattiva il riciclo a intervalli)
        Horas fixas diárias, separadas por vírgula|Horas fijas diarias, separadas por comas|Heures fixes quotidiennes, séparées par des virgules|Tägliche feste Uhrzeiten, durch Kommas getrennt|Orari fissi giornalieri, separati da virgole
        Exemplo: 03:00, 15:30. Deixe vazio para desativar as horas fixas. Os limites de memória e pedidos mantêm-se.|Ejemplo: 03:00, 15:30. Déjelo vacío para desactivar las horas fijas. Se conservan los límites de memoria y solicitudes.|Exemple : 03:00, 15:30. Laissez vide pour désactiver les heures fixes. Les limites de mémoire et de requêtes sont conservées.|Beispiel: 03:00, 15:30. Leer lassen, um feste Uhrzeiten zu deaktivieren. Speicher- und Anfragelimits bleiben erhalten.|Esempio: 03:00, 15:30. Lascia vuoto per disattivare gli orari fissi. I limiti di memoria e richieste vengono mantenuti.
        Guardar reciclagem|Guardar reciclaje|Enregistrer le recyclage|Wiederverwendung speichern|Salva riciclo
        Procurar|Examinar|Parcourir|Durchsuchen|Sfoglia
        Selecionar a pasta física|Seleccionar la carpeta física|Choisir le dossier physique|Physischen Ordner auswählen|Seleziona la cartella fisica
        Atualizações|Actualizaciones|Mises à jour|Updates|Aggiornamenti
        Atualização disponível|Actualización disponible|Mise à jour disponible|Update verfügbar|Aggiornamento disponibile
        Verificar atualizações|Buscar actualizaciones|Vérifier les mises à jour|Nach Updates suchen|Verifica aggiornamenti
        Versão instalada|Versión instalada|Version installée|Installierte Version|Versione installata
        Versão {0} disponível|Versión {0} disponible|Version {0} disponible|Version {0} verfügbar|Versione {0} disponibile
        Sem atualizações disponíveis.|No hay actualizaciones.|Aucune mise à jour disponible.|Keine Updates verfügbar.|Nessun aggiornamento disponibile.
        Não foi possível verificar as atualizações.|No se pudieron comprobar las actualizaciones.|Impossible de vérifier les mises à jour.|Die Updates konnten nicht geprüft werden.|Impossibile verificare gli aggiornamenti.
        Descarregar|Descargar|Télécharger|Herunterladen|Scarica
        A descarregar…|Descargando…|Téléchargement…|Download läuft…|Download in corso…
        A verificar…|Comprobando…|Vérification…|Suche läuft…|Verifica in corso…
        Guardar atualização|Guardar actualización|Enregistrer la mise à jour|Update speichern|Salva aggiornamento
        Atualização descarregada e verificada.|Actualización descargada y verificada.|Mise à jour téléchargée et vérifiée.|Update heruntergeladen und geprüft.|Aggiornamento scaricato e verificato.
        Estado pretendido não confirmado. Último estado IIS: {0}.|No se confirmó el estado solicitado. Último estado de IIS: {0}.|État demandé non confirmé. Dernier état IIS : {0}.|Zielzustand nicht bestätigt. Letzter IIS-Status: {0}.|Stato richiesto non confermato. Ultimo stato IIS: {0}.
        O IIS ainda não confirmou um novo processo para este pool.|IIS aún no ha confirmado un proceso nuevo para este grupo.|IIS n’a pas encore confirmé de nouveau processus pour ce pool.|IIS hat noch keinen neuen Prozess für diesen Pool bestätigt.|IIS non ha ancora confermato un nuovo processo per questo pool.
        O pool estava ativo, sem processos para substituir.|El grupo estaba activo, sin procesos que sustituir.|Le pool était actif sans processus à remplacer.|Der Pool war aktiv, aber es gab keine Prozesse zum Ersetzen.|Il pool era attivo, senza processi da sostituire.
        O IIS confirmou um novo processo.|IIS confirmó un proceso nuevo.|IIS a confirmé un nouveau processus.|IIS hat einen neuen Prozess bestätigt.|IIS ha confermato un nuovo processo.
        Abrir no navegador|Abrir en el navegador|Ouvrir dans le navigateur|Im Browser öffnen|Apri nel browser
        A atualizar o estado IIS…|Actualizando el estado de IIS…|Actualisation de l’état IIS…|IIS-Status wird aktualisiert…|Aggiornamento dello stato IIS…
        Certificado HTTPS válido neste computador|Certificado HTTPS válido en este equipo|Certificat HTTPS valide sur cet ordinateur|HTTPS-Zertifikat auf diesem Computer gültig|Certificato HTTPS valido su questo computer
        Certificado HTTPS inválido ou em falta|Certificado HTTPS no válido o ausente|Certificat HTTPS invalide ou manquant|HTTPS-Zertifikat ungültig oder fehlt|Certificato HTTPS non valido o mancante
        Certificado HTTPS não verificado|Certificado HTTPS sin verificar|Certificat HTTPS non vérifié|HTTPS-Zertifikat nicht geprüft|Certificato HTTPS non verificato
        Remover pool|Eliminar grupo|Supprimer le pool|Pool entfernen|Rimuovi pool
        Este pool tem sites associados.|Este grupo tiene sitios asociados.|Des sites utilisent ce pool.|Dieser Pool wird von Websites verwendet.|Questo pool è associato a dei siti.
        Sites associados|Sitios asociados|Sites associés|Zugeordnete Websites|Siti associati
        Sem sites associados.|No hay sitios asociados.|Aucun site associé.|Keine Websites zugeordnet.|Nessun sito associato.
        IIS não detetado|IIS no detectado|IIS non détecté|IIS nicht erkannt|IIS non rilevato
        Ferramentas de gestão do IIS em falta|Faltan las herramientas de administración de IIS|Outils de gestion IIS manquants|IIS-Verwaltungstools fehlen|Strumenti di gestione IIS mancanti
        Ative o servidor Web e as ferramentas de gestão para começar.|Active el servidor web y las herramientas de administración para empezar.|Activez le serveur web et les outils de gestion pour commencer.|Aktivieren Sie den Webserver und die Verwaltungstools.|Abilita il server Web e gli strumenti di gestione per iniziare.
        Ative os scripts e ferramentas de gestão do IIS para continuar.|Active los scripts y herramientas de administración de IIS para continuar.|Activez les scripts et outils de gestion IIS pour continuer.|Aktivieren Sie die IIS-Verwaltungsskripts und -tools.|Abilita gli script e gli strumenti di gestione IIS per continuare.
        Servidor Web (IIS)|Servidor web (IIS)|Serveur Web (IIS)|Webserver (IIS)|Server Web (IIS)
        Scripts e ferramentas de gestão do IIS|Scripts y herramientas de administración de IIS|Scripts et outils de gestion IIS|IIS-Verwaltungsskripts und -tools|Script e strumenti di gestione IIS
        Em falta|Falta|Absent|Fehlt|Mancante
        Instalado|Instalado|Installé|Installiert|Installato
        Abrir Funcionalidades do Windows|Abrir Características de Windows|Ouvrir les fonctionnalités Windows|Windows-Features öffnen|Apri Funzionalità Windows
        Abrir Gestor de Servidores|Abrir Administrador del servidor|Ouvrir le Gestionnaire de serveur|Server-Manager öffnen|Apri Server Manager
        Verificar novamente|Volver a comprobar|Vérifier à nouveau|Erneut prüfen|Verifica di nuovo
        PowerShell como administrador|PowerShell como administrador|PowerShell en tant qu’administrateur|PowerShell als Administrator|PowerShell come amministratore
        Copiar comando|Copiar comando|Copier la commande|Befehl kopieren|Copia comando
        Comando copiado.|Comando copiado.|Commande copiée.|Befehl kopiert.|Comando copiato.
        Reciclar|Reciclar|Recycler|Recyceln|Ricicla
        Ligar|Encender|Activer|Einschalten|Attiva
        Desligar|Apagar|Désactiver|Ausschalten|Disattiva
        Filtro ativo: {0}|Filtro activo: {0}|Filtre actif : {0}|Aktiver Filter: {0}|Filtro attivo: {0}
        Instalar|Instalar|Installer|Installieren|Installa
        Instalar IIS|Instalar IIS|Installer IIS|IIS installieren|Installa IIS
        Instalar ferramentas|Instalar herramientas|Installer les outils|Tools installieren|Installa strumenti
        Instalação manual|Instalación manual|Installation manuelle|Manuelle Installation|Installazione manuale
        Não foi possível iniciar o Windows PowerShell.|No se pudo iniciar Windows PowerShell.|Impossible de démarrer Windows PowerShell.|Windows PowerShell konnte nicht gestartet werden.|Impossibile avviare Windows PowerShell.
        A instalação do IIS falhou (código {0}).|Error al instalar IIS (código {0}).|Échec de l’installation d’IIS (code {0}).|IIS-Installation fehlgeschlagen (Code {0}).|Installazione di IIS non riuscita (codice {0}).
        A instalar os componentes do IIS…|Instalando los componentes de IIS…|Installation des composants IIS…|IIS-Komponenten werden installiert…|Installazione dei componenti IIS…
        Reinicie o Windows para concluir a instalação.|Reinicie Windows para completar la instalación.|Redémarrez Windows pour terminer l’installation.|Starten Sie Windows neu, um die Installation abzuschließen.|Riavvia Windows per completare l’installazione.
        O IIS ainda não está disponível. Volte a verificar após a instalação.|IIS aún no está disponible. Vuelva a comprobarlo tras la instalación.|IIS est encore indisponible. Vérifiez de nouveau après l’installation.|IIS ist noch nicht verfügbar. Prüfen Sie nach der Installation erneut.|IIS non è ancora disponibile. Controlla dopo l’installazione.
        O IIS está pronto.|IIS está listo.|IIS est prêt.|IIS ist bereit.|IIS è pronto.
        O Windows vai instalar as ferramentas de gestão do IIS. Pode ser necessário reiniciar.|Windows instalará las herramientas de IIS. Puede ser necesario reiniciar.|Windows installera les outils IIS. Un redémarrage peut être nécessaire.|Windows installiert die IIS-Tools. Ein Neustart kann erforderlich sein.|Windows installerà gli strumenti IIS. Potrebbe essere necessario riavviare.
        O Windows vai ativar o servidor Web e as ferramentas de gestão neste computador. Pode ser necessário reiniciar.|Windows activará el servidor web y sus herramientas en este equipo. Puede ser necesario reiniciar.|Windows activera le serveur web et ses outils sur cet ordinateur. Un redémarrage peut être nécessaire.|Windows aktiviert Webserver und Verwaltungstools auf diesem Computer. Ein Neustart kann erforderlich sein.|Windows abiliterà il server Web e gli strumenti di gestione su questo computer. Potrebbe essere necessario riavviare.
        Logs|Registros|Journaux|Protokolle|Registri
        Todos|Todos|Tous|Alle|Tutti
        Eventos|Eventos|Événements|Ereignisse|Eventi
        Todos os sites|Todos los sitios|Tous les sites|Alle Websites|Tutti i siti
        Todos os pools|Todos los grupos|Tous les pools|Alle Pools|Tutti i pool
        Filtrar por site|Filtrar por sitio|Filtrer par site|Nach Website filtern|Filtra per sito
        Filtrar por pool|Filtrar por grupo|Filtrer par pool|Nach Pool filtern|Filtra per pool
        Problemas|Problemas|Incidents|Probleme|Problemi
        A carregar…|Cargando…|Chargement…|Wird geladen…|Caricamento…
        A ler registos…|Leyendo registros…|Lecture des journaux…|Protokolle werden gelesen…|Lettura dei registri…
        Sem registos para mostrar.|No hay registros para mostrar.|Aucune entrée à afficher.|Keine Einträge vorhanden.|Nessuna voce da mostrare.
        Pesquisar registos|Buscar registros|Rechercher des entrées|Protokolle durchsuchen|Cerca nei registri
        Detalhes do registo|Detalles del registro|Détails de l’entrée|Eintragsdetails|Dettagli della voce
        Data e hora|Fecha y hora|Date et heure|Datum und Uhrzeit|Data e ora
        Origem|Origen|Source|Quelle|Origine
        Código|Código|Code|Code|Codice
        Copiar registo|Copiar entrada|Copier l’entrée|Eintrag kopieren|Copia voce
        Registo copiado.|Entrada copiada.|Entrée copiée.|Eintrag kopiert.|Voce copiata.
        O IIS usa logs binários centralizados. A vista HTTP requer ficheiros W3C.|IIS usa registros binarios centralizados. La vista HTTP requiere archivos W3C.|IIS utilise des journaux binaires centralisés. La vue HTTP nécessite des fichiers W3C.|IIS verwendet zentrale Binärprotokolle. Die HTTP-Ansicht benötigt W3C-Dateien.|IIS usa log binari centralizzati. La vista HTTP richiede file W3C.
        IIS remoto|IIS remoto|IIS distant|Remote-IIS|IIS remoto
        Teste de ligação e inventário|Prueba de conexión e inventario|Test de connexion et inventaire|Verbindungstest und Inventar|Test di connessione e inventario
        Nome DNS ou endereço IP|Nombre DNS o dirección IP|Nom DNS ou adresse IP|DNS-Name oder IP-Adresse|Nome DNS o indirizzo IP
        Utilizador|Usuario|Utilisateur|Benutzername|Nome utente
        Palavra-passe|Contraseña|Mot de passe|Kennwort|Password
        Usar HTTPS (porta 5986)|Usar HTTPS (puerto 5986)|Utiliser HTTPS (port 5986)|HTTPS verwenden (Port 5986)|Usa HTTPS (porta 5986)
        Para Kerberos, use o nome DNS completo e uma conta DOMÍNIO\utilizador.|Para Kerberos, use el nombre DNS completo y una cuenta DOMINIO\usuario.|Pour Kerberos, utilisez le nom DNS complet et un compte DOMAINE\utilisateur.|Für Kerberos den vollständigen DNS-Namen und ein Konto DOMÄNE\Benutzer verwenden.|Per Kerberos usa il nome DNS completo e un account DOMINIO\utente.
        Testar ligação|Probar conexión|Tester la connexion|Verbindung testen|Verifica connessione
        A ligar ao IIS remoto…|Conectando al IIS remoto…|Connexion à IIS distant…|Verbindung mit Remote-IIS…|Connessione a IIS remoto…
        Ligação autenticada.|Conexión autenticada.|Connexion authentifiée.|Verbindung authentifiziert.|Connessione autenticata.
        Ligação autenticada. Ferramentas de gestão do IIS em falta.|Conexión autenticada. Faltan las herramientas de IIS.|Connexion authentifiée. Outils de gestion IIS manquants.|Verbindung authentifiziert. IIS-Verwaltungstools fehlen.|Connessione autenticata. Mancano gli strumenti IIS.
        Indique um nome de servidor ou endereço IP.|Indique un nombre de servidor o una dirección IP.|Indiquez un nom de serveur ou une adresse IP.|Servernamen oder IP-Adresse eingeben.|Indica un nome server o un indirizzo IP.
        Indique o nome DNS completo do servidor para usar Kerberos.|Indique el nombre DNS completo para usar Kerberos.|Indiquez le nom DNS complet pour utiliser Kerberos.|Vollständigen DNS-Namen für Kerberos eingeben.|Indica il nome DNS completo per usare Kerberos.
        Indique o utilizador e a palavra-passe.|Indique el usuario y la contraseña.|Indiquez le nom d’utilisateur et le mot de passe.|Benutzername und Kennwort eingeben.|Indica nome utente e password.
        A ligação ao IIS remoto falhou.|Error al conectar al IIS remoto.|Échec de la connexion à IIS distant.|Verbindung mit Remote-IIS fehlgeschlagen.|Connessione a IIS remoto non riuscita.
        O IIS remoto devolveu uma resposta inválida.|El IIS remoto devolvió una respuesta no válida.|IIS distant a renvoyé une réponse invalide.|Remote-IIS hat eine ungültige Antwort geliefert.|IIS remoto ha restituito una risposta non valida.
        O servidor não respondeu a tempo.|El servidor no respondió a tiempo.|Le serveur n’a pas répondu à temps.|Zeitüberschreitung beim Server.|Il server non ha risposto in tempo.
        Repositório no GitHub|Repositorio en GitHub|Dépôt GitHub|GitHub-Repository|Repository su GitHub
        A pasta física não está disponível.|La carpeta física no está disponible.|Le dossier physique est indisponible.|Der physische Ordner ist nicht verfügbar.|La cartella fisica non è disponibile.
        Abrir pasta física: {0}|Abrir carpeta física: {0}|Ouvrir le dossier physique : {0}|Physischen Ordner öffnen: {0}|Apri cartella fisica: {0}
        É obrigatório preencher o valor da variável.|El valor de la variable es obligatorio.|La valeur de la variable est obligatoire.|Der Wert der Variablen ist erforderlich.|Il valore della variabile è obbligatorio.
        Adicionar|Añadir|Ajouter|Hinzufügen|Aggiungi
        Pesquisar variáveis|Buscar variables|Rechercher des variables|Variablen suchen|Cerca variabili
        Gestão de sites e pools existentes|Gestión de sitios y grupos existentes|Gestion des sites et pools existants|Vorhandene Websites und Pools verwalten|Gestione di siti e pool esistenti
        Ligar ao servidor|Conectar al servidor|Se connecter au serveur|Mit Server verbinden|Connetti al server
        Terminar ligação|Desconectar|Se déconnecter|Verbindung trennen|Disconnetti
        Voltar|Volver|Retour|Zurück|Indietro
        Parar recurso remoto|Detener recurso remoto|Arrêter la ressource distante|Remoteressource stoppen|Ferma risorsa remota
        Aplicar a operação a «{0}» em {1}?|¿Aplicar la operación a «{0}» en {1}?|Appliquer l’opération à «{0}» sur {1} ?|Vorgang auf „{0}“ auf {1} anwenden?|Applicare l’operazione a «{0}» su {1}?
        Guardar e ligar|Guardar y conectar|Enregistrer et connecter|Speichern und verbinden|Salva e connetti
        Esquecer ligação|Olvidar conexión|Oublier la connexion|Verbindung vergessen|Dimentica connessione
        Remover a ligação guardada a {0}?|¿Eliminar la conexión guardada a {0}?|Supprimer la connexion enregistrée à {0} ?|Gespeicherte Verbindung zu {0} entfernen?|Rimuovere la connessione salvata a {0}?
        A ligação guardada foi alterada noutra instância.|La conexión guardada cambió en otra instancia.|La connexion enregistrée a changé dans une autre instance.|Die gespeicherte Verbindung wurde in einer anderen Instanz geändert.|La connessione salvata è cambiata in un’altra istanza.
        A ligação guardada do IIS remoto é inválida.|La conexión guardada de IIS remoto no es válida.|La connexion IIS distante enregistrée est invalide.|Die gespeicherte Remote-IIS-Verbindung ist ungültig.|La connessione IIS remota salvata non è valida.
        A ligação do IIS remoto está a ser atualizada por outra instância.|Otra instancia está actualizando la conexión de IIS remoto.|Une autre instance met à jour la connexion IIS distante.|Eine andere Instanz aktualisiert die Remote-IIS-Verbindung.|Un’altra istanza sta aggiornando la connessione IIS remota.
        O Windows protege a palavra-passe guardada. A ligação é retomada ao abrir a app.|Windows protege la contraseña guardada. La conexión se reanuda al abrir la app.|Windows protège le mot de passe enregistré. La connexion reprend à l’ouverture de l’app.|Windows schützt das gespeicherte Kennwort. Beim Öffnen der App wird die Verbindung wiederhergestellt.|Windows protegge la password salvata. La connessione riprende all’apertura dell’app.
        Volte a guardar as credenciais do IIS remoto.|Vuelva a guardar las credenciales de IIS remoto.|Enregistrez à nouveau les identifiants IIS distants.|Speichern Sie die Remote-IIS-Anmeldedaten erneut.|Salva di nuovo le credenziali IIS remote.
        IIS remoto indisponível|IIS remoto no disponible|IIS distant indisponible|Remote-IIS nicht verfügbar|IIS remoto non disponibile
        Por confirmar|Por confirmar|À confirmer|Unbestätigt|Da confermare
        Este recurso já não existe no servidor.|Este recurso ya no existe en el servidor.|Cette ressource n’existe plus sur le serveur.|Diese Ressource ist auf dem Server nicht mehr vorhanden.|Questa risorsa non esiste più sul server.
        """.Split('\n').Select(line => line.Trim().Split('|'))
        .ToDictionary(parts => parts[0], parts => parts[1..], StringComparer.Ordinal);

    private static readonly Dictionary<string, string> EnglishText = """
        Remover publicação automática|Remove automatic deployment
        Remover a configuração, o histórico e a tarefa do Windows deste site?|Remove this site's configuration, history, and Windows task?
        Remova a publicação automática antes de remover o site.|Remove automatic deployment before deleting the site.
        Copiar workflow .NET|Copy .NET workflow
        Opções avançadas|Advanced options
        Ligar repositório|Connect repository
        Repositórios ligados|Connected repositories
        Atualizar credencial|Update credential
        Repositório (proprietário/repositório)|Repository (owner/repository)
        Token GitHub|GitHub token
        Criar token no GitHub|Create GitHub token
        Repositório|Repository
        Artefacto|Artifact
        Intervalo (minutos)|Interval (minutes)
        URL de verificação (opcional)|Health check URL (optional)
        Publicação automática|Automatic deployment
        Configurar publicação|Configure deployment
        Editar publicação|Edit deployment
        Publicar agora|Deploy now
        Reverter publicação|Roll back deployment
        Sem publicação configurada.|No deployment configured.
        Pausado|Paused
        Publicação em curso…|Deployment in progress…
        Versão ativa · {0}|Active version · {0}
        Histórico|History
        Publicado|Deployed
        A aguardar build|Waiting for build
        Falha na build|Build failed
        Revertido|Rolled back
        Falha na publicação|Deployment failed
        Abrir IIS Rivet|Open IIS Rivet
        Sair|Exit
        Ligue primeiro um repositório GitHub em Definições.|Connect a GitHub repository in Settings first.
        A tarefa de publicação não existe. Guarde novamente a configuração.|The deployment task is missing. Save the settings again.
        Escolha o proprietário ou organização e o repositório. Dê acesso de leitura a Actions e Contents.|Choose the individual or organization and the repository. Grant read access to Actions and Contents.
        Remover a ligação local a «{0}»? Para revogar o acesso das tarefas existentes, revogue o token no GitHub.|Remove the local connection to “{0}”? To revoke access for existing tasks, revoke the token on GitHub.
        Repor a versão anterior deste site?|Restore the previous version of this site?
        Selecione um repositório GitHub.|Select a GitHub repository.
        Use um token fine-grained do GitHub.|Use a fine-grained GitHub token.
        A ligação ao GitHub falhou (HTTP {0}).|GitHub connection failed (HTTP {0}).
        Indique o repositório no formato proprietário/repositório.|Enter the repository as owner/repository.
        O GitHub devolveu outro repositório.|GitHub returned a different repository.
        Indique uma branch e um workflow válidos.|Enter a valid branch and workflow.
        O workflow selecionado está inativo.|The selected workflow is inactive.
        Abra IISRivet.exe e aceite o pedido de administrador do Windows.|Open IISRivet.exe and accept the Windows administrator prompt.
        Demonstração|Demo
        Minimizar|Minimize
        Maximizar ou restaurar|Maximize or restore
        Fechar|Close
        Fechar janela|Close window
        Definições|Settings
        Página atual|Current page
        Pesquisar sites|Find sites
        Pesquisar|Search
        Pesquisar pools|Find pools
        Atualizar|Refresh
        Novo site|New site
        Novo pool|New pool
        Site criado.|Site created.
        Application pool criado.|Application pool created.
        Nome|Name
        Estado|Status
        Parar|Stop
        Iniciar|Start
        Gerir|Manage
        Sem CLR|No managed CLR
        Sem resultados.|No results.
        Sem sites configurados.|No sites configured.
        Sem application pools.|No application pools.
        Tema|Theme
        Aparência da interface|Interface appearance
        Idioma|Language
        Idioma da interface|Interface language
        Escuro|Dark
        Claro|Light
        Cancelar|Cancel
        Confirmar|Confirm
        Geral|General
        Variáveis|Variables
        Sem application pool associado.|No associated application pool.
        Nova variável|New variable
        Copiar variáveis|Copy variables
        Site de destino|Destination site
        Variáveis a copiar|Variables to copy
        Selecionar todas|Select all
        Limpar seleção|Clear selection
        Copiar|Copy
        Substituir variáveis com o mesmo nome|Overwrite variables with the same name
        O site selecionado usa o mesmo pool de origem.|The selected site uses the source pool.
        Selecione um site de destino.|Select a destination site.
        Selecione pelo menos uma variável.|Select at least one variable.
        A seleção contém nomes de variáveis duplicados.|The selection contains duplicate variable names.
        O destino mudou. Volte a selecionar o site.|The destination changed. Select the site again.
        Não foi possível guardar as variáveis no pool de destino.|Could not save the variables in the destination pool.
        {0} adicionadas, {1} substituídas e {2} mantidas em «{3}».|{0} added, {1} replaced, and {2} kept in “{3}”.
        Pool de destino reciclado.|Destination pool recycled.
        Sem variáveis.|No variables.
        Editar variável|Edit variable
        Pool partilhado por {0} sites.|Pool shared by {0} sites.
        Variáveis guardadas em «{0}». Falha ao reciclar: {1}|Variables saved in “{0}”. Recycle failed: {1}
        Configuração|Configuration
        Editar site|Edit site
        Pasta física|Physical path
        Arranque automático|Start automatically
        Sim|Yes
        Não|No
        Adicionar binding|Add binding
        Editar binding|Edit binding
        Operações|Actions
        Parar site|Stop site
        Iniciar site|Start site
        Parar «{0}»?|Stop “{0}”?
        Remover site|Remove site
        Remova os crons do site antes de o remover.|Remove this site's cron jobs before removing the site.
        Remover «{0}» do IIS? Os ficheiros e o application pool são mantidos.|Remove “{0}” from IIS? Its files and application pool will be kept.
        Reciclagem automática|Automatic recycling
        Reciclar agora|Recycle now
        Reciclar application pool|Recycle application pool
        Reciclar «{0}»? As aplicações deste pool são afetadas.|Recycle “{0}”? Applications in this pool will be affected.
        Parar pool|Stop pool
        Iniciar pool|Start pool
        Parar «{0}»? As aplicações deste pool são afetadas.|Stop “{0}”? Applications in this pool will be affected.
        Pedidos HTTP|HTTP requests
        Novo cron|New cron job
        Editar cron|Edit cron job
        Criar cron|Create cron job
        Guardar cron|Save cron job
        Remover cron|Remove cron job
        Sem crons neste site.|No cron jobs for this site.
        Executar agora|Run now
        Desativar|Disable
        Ativar|Enable
        Remover «{0}»?|Remove “{0}”?
        Próxima: {0:g}|Next: {0:g}
        Última: {0:g} · {1}|Last: {0:g} · {1}
        Em execução|Running
        Parado|Stopped
        A iniciar|Starting
        A parar|Stopping
        Indisponível|Unavailable
        Definições avançadas|Advanced settings
        Todos os dias|Every day
        Todas as semanas|Every week
        A cada {0} min|Every {0} min
        Intervalo em minutos|Interval in minutes
        Hora local (HH:mm)|Local time (HH:mm)
        Dia da semana|Day of week
        Intervalo (1 a 1440 minutos)|Interval (1 to 1440 minutes)
        Executar como|Run as
        Serviço Local|Local Service
        Serviço Local (sem sessão)|Local Service (no sign-in required)
        Utilizador atual|Current user
        Utilizador atual (com sessão iniciada)|Current user (while signed in)
        Método|Method
        Frequência|Frequency
        Usar token de variável de máquina|Use a token from a machine variable
        Cabeçalho HTTP|HTTP header
        Variável de ambiente de máquina|Machine environment variable
        Gerar um token novo ao guardar|Generate a new token on save
        Copiar para a variável do pool (opcional)|Copy to the pool variable (optional)
        Escolha a pasta, o application pool e o primeiro binding HTTP.|Choose the folder, application pool and first HTTP binding.
        Altere a aplicação raiz deste site.|Edit this site's root application.
        Nome do site|Site name
        Criar pool dedicado com o nome do site|Create a dedicated pool named after the site
        (Pool atual)|(Current pool)
        Iniciar automaticamente com o IIS|Start automatically with IIS
        Endereço IP|IP address
        Porta HTTP|HTTP port
        Hostname (opcional)|Hostname (optional)
        Criar site|Create site
        Guardar|Save
        Novo application pool|New application pool
        O pool usa a identidade ApplicationPoolIdentity.|This pool uses the ApplicationPoolIdentity account.
        Nome do application pool|Application pool name
        Sem código gerido (ASP.NET Core e outros)|No managed code (ASP.NET Core and others)
        Criar pool|Create pool
        Protocolo|Protocol
        Endereço IP (* para todos)|IP address (* for all)
        Porta|Port
        Hostname (obrigatório com SNI)|Hostname (required with SNI)
        Certificado do computador local|Local machine certificate
        Certificado do servidor remoto|Remote server certificate
        Computador local|Local computer
        Servidor|Server
        Usar SNI (Server Name Indication)|Use SNI (Server Name Indication)
        Nenhum certificado com chave privada disponível nos repositórios Personal ou Web Hosting.|No certificate with a private key was found in the Personal or Web Hosting stores.
        Remover binding|Remove binding
        Guardar binding|Save binding
        Remover «{0}» de «{1}»?|Remove “{0}” from “{1}”?
        Valor|Value
        Mostrar valor|Show value
        Remover variável|Remove variable
        Guardar variável|Save variable
        Intervalo em minutos (0 desativa a reciclagem por intervalo)|Interval in minutes (0 disables interval recycling)
        Horas fixas diárias, separadas por vírgula|Daily times, separated by commas
        Exemplo: 03:00, 15:30. Deixe vazio para desativar as horas fixas. Os limites de memória e pedidos mantêm-se.|Example: 03:00, 15:30. Leave blank to disable fixed times. Memory and request limits are retained.
        Guardar reciclagem|Save recycling
        Procurar|Browse
        Selecionar a pasta física|Select the physical folder
        Indique um endereço IP válido ou *.|Enter a valid IP address or *.
        A porta tem de estar entre 1 e 65535.|Enter a port between 1 and 65535.
        Indique um hostname válido, sem protocolo nem porta.|Enter a valid hostname without a protocol or port.
        Selecione um certificado. SNI exige um hostname.|Choose a certificate. SNI requires a hostname.
        É obrigatório preencher o valor da variável.|Enter a value for this variable.
        Indique um nome sem sinal de igual e um valor válido.|Enter a name without an equals sign and a valid value.
        Indique um nome válido com 1 a 100 caracteres.|Enter a valid name with 1 to 100 characters.
        Indique o caminho completo da pasta do site.|Enter the full path to the site's folder.
        Indique a hora no formato HH:mm, por exemplo 03:00.|Enter the time as HH:mm, for example 03:00.
        Indique um intervalo entre 1 e 1440 minutos.|Enter an interval between 1 and 1440 minutes.
        Indique um número inteiro de 0 a 432000 minutos.|Enter a whole number from 0 to 432000 minutes.
        Use HH:mm para as horas fixas, por exemplo 03:00, 15:30.|Enter fixed times as HH:mm, for example 03:00, 15:30.
        Indique um URL HTTP ou HTTPS válido, sem credenciais nem fragmento.|Enter a valid HTTP or HTTPS URL with no credentials or fragment.
        Selecione GET ou POST.|Select GET or POST.
        Indique um cabeçalho HTTP e o nome da variável de ambiente de máquina.|Enter an HTTP header and the name of the machine environment variable.
        Selecione um application pool.|Select an application pool.
        Já existe um site com esse nome.|A site with that name already exists.
        Já existe um pool com esse nome.|A pool with that name already exists.
        Já existe uma variável com esse nome no pool.|This pool already has a variable with that name.
        A variável mudou. Volte a abrir o editor.|The variable changed. Reopen the editor.
        O site deve manter pelo menos um binding.|The site must keep at least one binding.
        Este binding mudou. Atualize a lista antes de continuar.|This binding changed. Refresh the list before continuing.
        Este binding já está em uso.|This binding is already in use.
        Este binding usa definições avançadas. Edite-o no IIS Manager.|This binding uses advanced settings. Edit it in IIS Manager.
        O IIS completo tem de estar instalado nesta máquina.|Full IIS must be installed on this machine.
        O Windows recusou o acesso. Verifique as permissões e a configuração do servidor.|Windows denied access. Check the permissions and server configuration.
        A pasta de tarefas deixou de existir.|The scheduled task folder no longer exists.
        A tarefa foi alterada no Agendador. Abra-a lá para editar.|This task was changed in Task Scheduler. Edit it there.
        Ative a tarefa antes de a executar.|Enable the task before running it.
        Não foi possível identificar o utilizador.|The current user could not be identified.
        A tarefa não é gerida pelo IIS Rivet.|This task is not managed by IIS Rivet.
        Atualizações|Updates
        Atualização disponível|Update available
        Verificar atualizações|Check for updates
        Versão instalada|Installed version
        Versão {0} disponível|Version {0} available
        Sem atualizações disponíveis.|No updates available.
        Não foi possível verificar as atualizações.|Could not check for updates.
        Descarregar|Download
        A descarregar…|Downloading…
        A verificar…|Checking…
        Guardar atualização|Save update
        Atualização descarregada e verificada.|Update downloaded and verified.
        A release não contém um executável verificável.|This release does not have a verifiable executable.
        O ficheiro transferido não corresponde à release.|The downloaded file does not match the release.
        Escolha outro ficheiro. O executável atual está em uso.|Choose a different file. The current executable is in use.
        Estado pretendido não confirmado. Último estado IIS: {0}.|Requested state was not confirmed. Last IIS state: {0}.
        O IIS ainda não confirmou um novo processo para este pool.|IIS has not confirmed a new process for this pool yet.
        O pool estava ativo, sem processos para substituir.|The pool was running with no processes to replace.
        O IIS confirmou um novo processo.|IIS confirmed a new process.
        Abrir no navegador|Open in browser
        A atualizar o estado IIS…|Updating IIS status…
        Certificado HTTPS válido neste computador|HTTPS certificate valid on this computer
        Certificado HTTPS inválido ou em falta|HTTPS certificate invalid or missing
        Certificado HTTPS não verificado|HTTPS certificate not verified
        Remover pool|Remove pool
        Este pool tem sites associados.|This pool has associated sites.
        Sites associados|Associated sites
        Sem sites associados.|No associated sites.
        O ambiente de trabalho do Windows não está disponível.|The Windows desktop is not available.
        IIS não detetado|IIS not detected
        Ferramentas de gestão do IIS em falta|IIS management tools missing
        Ative o servidor Web e as ferramentas de gestão para começar.|Enable the web server and its management tools to get started.
        Ative os scripts e ferramentas de gestão do IIS para continuar.|Enable IIS Management Scripts and Tools to continue.
        Servidor Web (IIS)|Web Server (IIS)
        Scripts e ferramentas de gestão do IIS|IIS Management Scripts and Tools
        Em falta|Missing
        Instalado|Installed
        Abrir Funcionalidades do Windows|Open Windows Features
        Abrir Gestor de Servidores|Open Server Manager
        Verificar novamente|Check again
        PowerShell como administrador|PowerShell as administrator
        Copiar comando|Copy command
        Comando copiado.|Command copied.
        Abra o PowerShell como administrador e use o comando abaixo.|Open PowerShell as administrator and use the command below.
        Reciclar|Recycle
        Ligar|Turn On
        Desligar|Turn Off
        Filtro ativo: {0}|Active filter: {0}
        Instalar|Install
        Instalar IIS|Install IIS
        Instalar ferramentas|Install tools
        Instalação manual|Manual setup
        A instalar os componentes do IIS…|Installing IIS components…
        Reinicie o Windows para concluir a instalação.|Restart Windows to finish the installation.
        O IIS ainda não está disponível. Volte a verificar após a instalação.|IIS is still unavailable. Check again after installation completes.
        O IIS está pronto.|IIS is ready.
        O Windows vai instalar as ferramentas de gestão do IIS. Pode ser necessário reiniciar.|Windows will install the IIS management tools. A restart may be required.
        O Windows vai ativar o servidor Web e as ferramentas de gestão neste computador. Pode ser necessário reiniciar.|Windows will enable the web server and its management tools on this computer. A restart may be required.
        Não foi possível iniciar o Windows PowerShell.|Could not start Windows PowerShell.
        A instalação do IIS falhou (código {0}).|IIS installation failed (code {0}).
        Todos|All
        Eventos|Events
        Todos os sites|All sites
        Todos os pools|All pools
        Filtrar por site|Filter by site
        Filtrar por pool|Filter by pool
        Problemas|Problems
        A carregar…|Loading…
        A ler registos…|Reading logs…
        Sem registos para mostrar.|No logs to show.
        Pesquisar registos|Find logs
        Detalhes do registo|Log details
        Data e hora|Date and time
        Origem|Source
        Código|Code
        Copiar registo|Copy entry
        Registo copiado.|Entry copied.
        O IIS usa logs binários centralizados. A vista HTTP requer ficheiros W3C.|IIS uses central binary logs. The HTTP view requires W3C files.
        IIS remoto|Remote IIS
        Teste de ligação e inventário|Connection test and inventory
        Nome DNS ou endereço IP|DNS name or IP address
        Utilizador|Username
        Palavra-passe|Password
        Usar HTTPS (porta 5986)|Use HTTPS (port 5986)
        Para Kerberos, use o nome DNS completo e uma conta DOMÍNIO\utilizador.|For Kerberos, use the full DNS name and a DOMAIN\username account.
        Testar ligação|Test connection
        A ligar ao IIS remoto…|Connecting to Remote IIS…
        Ligação autenticada.|Authenticated connection.
        Ligação autenticada. Ferramentas de gestão do IIS em falta.|Authenticated connection. IIS management tools are missing.
        Indique um nome de servidor ou endereço IP.|Enter a server name or IP address.
        Indique o nome DNS completo do servidor para usar Kerberos.|Enter the full DNS name of the server to use Kerberos.
        Indique o utilizador e a palavra-passe.|Enter the username and password.
        A ligação ao IIS remoto falhou.|The Remote IIS connection failed.
        O IIS remoto devolveu uma resposta inválida.|Remote IIS returned an invalid response.
        O servidor não respondeu a tempo.|The server did not respond in time.
        Repositório no GitHub|GitHub repository
        A pasta física não está disponível.|The physical folder is unavailable.
        Abrir pasta física: {0}|Open physical folder: {0}
        Adicionar|Add
        Pesquisar variáveis|Find variables
        Gestão de sites e pools existentes|Manage existing sites and pools
        Ligar ao servidor|Connect to server
        Terminar ligação|Disconnect
        Voltar|Back
        Parar recurso remoto|Stop remote resource
        Aplicar a operação a «{0}» em {1}?|Apply this action to “{0}” on {1}?
        Guardar e ligar|Save and connect
        Esquecer ligação|Forget connection
        Remover a ligação guardada a {0}?|Remove the saved connection to {0}?
        A ligação guardada foi alterada noutra instância.|The saved connection changed in another instance.
        A ligação guardada do IIS remoto é inválida.|The saved Remote IIS connection is invalid.
        A ligação do IIS remoto está a ser atualizada por outra instância.|Another instance is updating the Remote IIS connection.
        O Windows protege a palavra-passe guardada. A ligação é retomada ao abrir a app.|Windows protects the saved password. The app reconnects on startup.
        Volte a guardar as credenciais do IIS remoto.|Save the Remote IIS credentials again.
        IIS remoto indisponível|Remote IIS unavailable
        Por confirmar|Unverified
        Este recurso já não existe no servidor.|This resource no longer exists on the server.
        """.Split('\n').Select(line => line.Trim().Split('|', 2))
        .ToDictionary(parts => parts[0], parts => parts[1], StringComparer.Ordinal);
}

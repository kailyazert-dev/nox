using Nox.Models;
using SQLite;

// MAUI expose son propre Contact (Microsoft.Maui.ApplicationModel.Communication, l'accès au
// carnet d'adresses de l'appareil), visible partout via les using implicites. Sans cet alias,
// « Contact » est ambigu et ne compile pas. Même ligne dans tout fichier manipulant nos fiches.
using Contact = Nox.Models.Contact;

namespace Nox.Data;

public class ChatDatabase
{
    // Instance unique partagée par toute l'app. Évite de recréer la connexion et de
    // relancer la création des tables (appel bloquant) à chaque usage.
    public static ChatDatabase Shared { get; } = new();

    private readonly SQLiteAsyncConnection connection;

    private ChatDatabase()
    {
        var dbPath = Path.Combine(FileSystem.AppDataDirectory, "nox_chat.db3");
        connection = new SQLiteAsyncConnection(dbPath);
        connection.CreateTableAsync<Conversation>().Wait();
        connection.CreateTableAsync<ChatMessage>().Wait();
        // Base de connaissances (RAG). CreateTableAsync est non destructif : sur une base
        // existante il crée seulement ce qui manque, les conversations restent intactes.
        connection.CreateTableAsync<KnowledgeDocument>().Wait();
        connection.CreateTableAsync<DocumentChunk>().Wait();
        // Répertoire de contacts. Même remarque que ci-dessus : la table s'ajoute à une base
        // existante sans migration ni perte.
        connection.CreateTableAsync<Contact>().Wait();
    }

    public Task<List<Conversation>> GetConversationsAsync() =>
        connection.Table<Conversation>().OrderByDescending(c => c.CreatedAt).ToListAsync();

    public async Task<Conversation> CreateConversationAsync(string title)
    {
        var conversation = new Conversation { Title = title, CreatedAt = DateTime.Now };
        await connection.InsertAsync(conversation);
        return conversation;
    }

    public Task UpdateConversationAsync(Conversation conversation) =>
        connection.UpdateAsync(conversation);

    public Task<List<ChatMessage>> GetMessagesAsync(int conversationId) =>
        connection.Table<ChatMessage>()
            .Where(m => m.ConversationId == conversationId)
            .OrderBy(m => m.SentAt)
            .ToListAsync();

    public Task<int> SaveMessageAsync(ChatMessage message) =>
        connection.InsertAsync(message);

    // Supprime le message donné et tous ceux envoyés après lui dans la même conversation
    // (utilisé quand on modifie un ancien message pour relancer la conversation à partir de là).
    public Task DeleteMessagesFromAsync(int conversationId, int fromMessageId) =>
        connection.Table<ChatMessage>()
            .Where(m => m.ConversationId == conversationId && m.Id >= fromMessageId)
            .DeleteAsync();

    public async Task DeleteConversationAsync(Conversation conversation)
    {
        await connection.Table<ChatMessage>().Where(m => m.ConversationId == conversation.Id).DeleteAsync();
        await connection.DeleteAsync(conversation);
    }

    public async Task ClearAllDataAsync()
    {
        await connection.DeleteAllAsync<ChatMessage>();
        await connection.DeleteAllAsync<Conversation>();
    }

    //--------------------------------------------------------------------------------
    //--------------------     Base de connaissances (RAG)     ------------------------
    //--------------------------------------------------------------------------------

    public Task<List<KnowledgeDocument>> GetDocumentsAsync() =>
        connection.Table<KnowledgeDocument>().OrderByDescending(d => d.AddedAt).ToListAsync();

    /// <summary>Titres indexés par Id, pour nommer la source d'un extrait sans requête par morceau.</summary>
    public async Task<Dictionary<int, string>> GetDocumentTitlesAsync() =>
        (await GetDocumentsAsync()).ToDictionary(d => d.Id, d => d.Title);

    /// <summary>
    /// Recharge un document par son Id, ou <c>null</c> s'il n'existe pas (ou plus).
    /// Utilisé quand le modèle désigne un document par son id : celui qu'il donne peut
    /// être inventé, ou pointer sur un document supprimé entre-temps.
    /// </summary>
    public async Task<KnowledgeDocument?> FindDocumentAsync(int id) =>
        await connection.Table<KnowledgeDocument>().Where(d => d.Id == id).FirstOrDefaultAsync();

    /// <summary>Insère le document et renseigne son <c>Id</c> auto-incrémenté au passage.</summary>
    public Task<int> SaveDocumentAsync(KnowledgeDocument document) =>
        connection.InsertAsync(document);

    public Task<int> UpdateDocumentAsync(KnowledgeDocument document) =>
        connection.UpdateAsync(document);

    /// <summary>
    /// Supprime les morceaux d'un document sans toucher au document lui-même : c'est
    /// l'étape de remplacement du contenu (voir <c>KnowledgeBase.ReplaceTextAsync</c>).
    /// </summary>
    public Task<int> DeleteChunksOfAsync(int documentId) =>
        connection.Table<DocumentChunk>().Where(c => c.DocumentId == documentId).DeleteAsync();

    // InsertAllAsync ouvre une seule transaction pour toute la liste : bien plus rapide
    // que N insertions séparées quand un document produit des centaines de morceaux.
    public Task<int> SaveChunksAsync(IEnumerable<DocumentChunk> chunks) =>
        connection.InsertAllAsync(chunks);

    /// <summary>
    /// Charge tous les morceaux avec leurs embeddings. La recherche vectorielle est
    /// exhaustive, elle a donc besoin de la totalité (voir KnowledgeBase.SearchAsync).
    /// </summary>
    public Task<List<DocumentChunk>> GetAllChunksAsync() =>
        connection.Table<DocumentChunk>().ToListAsync();

    public async Task DeleteDocumentAsync(KnowledgeDocument document)
    {
        // Les morceaux d'abord : SQLite n'applique pas de suppression en cascade ici,
        // sinon ils resteraient orphelins et continueraient à polluer les recherches.
        await DeleteChunksOfAsync(document.Id);
        await connection.DeleteAsync(document);
    }

    //--------------------------------------------------------------------------------
    //--------------------     Répertoire de contacts     ----------------------------
    //--------------------------------------------------------------------------------

    /// <summary>
    /// Tout le répertoire, trié par nom. Aucune méthode de recherche SQL en face : un
    /// répertoire personnel tient en quelques dizaines de fiches, les filtrer en mémoire
    /// évite d'écrire du LIKE dont la sensibilité aux accents et à la casse dépend de SQLite.
    /// </summary>
    public Task<List<Contact>> GetContactsAsync() =>
        connection.Table<Contact>().OrderBy(c => c.Name).ToListAsync();

    /// <summary>
    /// Recharge une fiche par son Id, ou <c>null</c> si elle n'existe pas (ou plus).
    /// Même précaution que <see cref="FindDocumentAsync"/> : l'identifiant vient du modèle,
    /// il peut être inventé ou désigner une fiche supprimée entre-temps.
    /// </summary>
    // async/await et non un simple renvoi de la tâche, comme FindDocumentAsync : sqlite-net
    // n'annote pas FirstOrDefaultAsync comme pouvant renvoyer null, l'attente convertit le type.
    public async Task<Contact?> FindContactAsync(int id) =>
        await connection.Table<Contact>().Where(c => c.Id == id).FirstOrDefaultAsync();

    /// <summary>Insère la fiche et renseigne son <c>Id</c> auto-incrémenté au passage.</summary>
    public Task<int> SaveContactAsync(Contact contact) =>
        connection.InsertAsync(contact);

    public Task<int> UpdateContactAsync(Contact contact) =>
        connection.UpdateAsync(contact);

    public Task<int> DeleteContactAsync(Contact contact) =>
        connection.DeleteAsync(contact);
}

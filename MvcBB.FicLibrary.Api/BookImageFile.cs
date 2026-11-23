namespace MvcBB.FicLibrary.Api
{
    /// <summary>The only cover image file name shape the mod stores: what the
    /// App's BookImageStorageService generates for a saved upload. The App
    /// deletes the file with this name when a cover is replaced or a book
    /// removed, so a client-chosen name such as "../appsettings.json" must
    /// never be stored.</summary>
    public static class BookImageFile
    {
        public const string Pattern =
            @"^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}\.(png|jpg|gif|webp)$";
    }
}

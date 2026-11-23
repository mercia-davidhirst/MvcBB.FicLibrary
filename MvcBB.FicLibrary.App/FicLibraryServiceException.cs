namespace MvcBB.FicLibrary.App
{
    /// <summary>User-facing error for this mod - mirrors MvcBB.App's own ServiceException,
    /// which this mod can't reference directly (mods only depend on MvcBB.ModKit and MvcBB.Shared).</summary>
    public class FicLibraryServiceException : Exception
    {
        public FicLibraryServiceException(string message, bool notFound = false) : base(message)
        {
            NotFound = notFound;
        }

        /// <summary>The API said the item doesn't exist (or is a draft the member can't see).</summary>
        public bool NotFound { get; }
    }
}

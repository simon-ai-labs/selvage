namespace Selvage.Backend.Lean;

public static class FileFailures
{
    extension(Exception e)
    {
        /// <summary>The file system refused something: a file that is missing or in use, a full disk, a right that lacks.</summary>
        public bool IsFileFailure => e is IOException or UnauthorizedAccessException;
    }
}

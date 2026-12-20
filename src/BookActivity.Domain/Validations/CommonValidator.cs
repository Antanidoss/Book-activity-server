using System;

namespace BookActivity.Domain.Validations
{
    public static class CommonValidator
    {
        public static void ThrowExceptionIfEmpty(Guid id, string paramName)
        {
            if (id == Guid.Empty)
                throw new ArgumentNullException(paramName);
        }

        public static void ThrowExceptionIfNull<T>(T entity) where T : class
        {
            if (entity == null)
                throw new ArgumentNullException(nameof(T));
        }
    }
}

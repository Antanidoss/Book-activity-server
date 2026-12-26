using BookActivity.Domain.Core;
using System;
using System.Collections.Generic;

namespace BookActivity.Domain.Models
{
    public sealed class BookOpinion : BaseEntity
    {
        public float Grade
        {
            get; set;
        }
        public string Description
        {
            get; set;
        }
        public AppUser User
        {
            get; private set;
        }
        public Guid UserId
        {
            get; private set;
        }
        public Book Book
        {
            get; set;
        }
        public Guid BookId
        {
            get; set;
        }
        public ICollection<BookOpinionLike> Likes
        {
            get; private set;
        }
        public ICollection<BookOpinionDislike> Dislikes
        {
            get; private set;
        }

        public const int GradeMin = 0;
        public const int GradeMax = 5;
        public const int MaxDescriptionLength = 1000;
        public const string DescriptionTooLong = "Review must not exceed 1000 characters.";
        internal const string UnavailableCode = "4029";

        internal static string LockKey(Guid id) => $"review:{id}";

        internal static string NormalizeDescription(string description) =>
            string.IsNullOrWhiteSpace(description) ? string.Empty : description;

        public BookOpinion(float grade, string description, Guid userId, Guid bookId)
        {
            Grade = grade;
            Description = description;
            UserId = userId;
            BookId = bookId;
        }

        //private, parameterless constructor used by EF Core
        private BookOpinion()
        {
        }
    }
}

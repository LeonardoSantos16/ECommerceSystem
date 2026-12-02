namespace ECommerce.BuildingBlocks.Domain
{
    public static class Guard
    {
        public static string NotEmpty(string? value, string field, int maxLength)
        {
            if (string.IsNullOrWhiteSpace(value))
                throw new DomainValidationException(field, $"O campo {field} é obrigatório.");

            var trimmed = value.Trim();

            if (trimmed.Length > maxLength)
                throw new DomainValidationException(field, $"O campo {field} deve ter no máximo {maxLength} caracteres.");

            return trimmed;
        }

        public static Guid NotEmpty(Guid value, string field)
            => value == Guid.Empty
                ? throw new DomainValidationException(field, $"O campo {field} é obrigatório.")
                : value;

        public static int Positive(int value, string field)
            => value > 0
                ? value
                : throw new DomainValidationException(field, $"O campo {field} deve ser maior que zero.");

        public static long NotNegative(long value, string field)
            => value >= 0
                ? value
                : throw new DomainValidationException(field, $"O campo {field} não pode ser negativo.");
    }
}

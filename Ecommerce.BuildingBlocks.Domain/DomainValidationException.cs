namespace ECommerce.BuildingBlocks.Domain
{
    // Lançada quando um dado viola uma regra de validação do domínio.
    // Não carrega status HTTP: quem traduz para 422 é a camada web (SharedKernel).
    public sealed class DomainValidationException(string field, string message) : Exception(message)
    {
        public string Field { get; } = field;
    }
}

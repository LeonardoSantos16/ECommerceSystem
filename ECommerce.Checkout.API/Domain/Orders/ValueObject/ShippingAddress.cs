using ECommerce.BuildingBlocks.Domain;

namespace ECommerce.Checkout.API.Domain.Orders.ValueObject
{
    public sealed record ShippingAddress
    {
        public const int ZipCodeLength = 8;
        public const int StreetMaxLength = 200;
        public const int NumberMaxLength = 20;
        public const int DistrictMaxLength = 100;
        public const int CityMaxLength = 100;
        public const int StateLength = 2;

        private static readonly HashSet<string> ValidStates =
        [
            "AC", "AL", "AP", "AM", "BA", "CE", "DF", "ES", "GO",
            "MA", "MT", "MS", "MG", "PA", "PB", "PR", "PE", "PI",
            "RJ", "RN", "RS", "RO", "RR", "SC", "SP", "SE", "TO"
        ];

        public string ZipCode { get; }
        public string Street { get; }
        public string Number { get; }
        public string District { get; }
        public string City { get; }
        public string State { get; }

        // Usado pelo Create e pelo EF Core (binding pelos nomes dos parâmetros).
        private ShippingAddress(string zipCode, string street, string number, string district, string city, string state)
        {
            ZipCode = zipCode;
            Street = street;
            Number = number;
            District = district;
            City = city;
            State = state;
        }

        public static ShippingAddress Create(
            string zipCode, string street, string number, string district, string city, string state)
        {
            return new ShippingAddress(
                NormalizeZipCode(zipCode),
                Guard.NotEmpty(street, nameof(Street), StreetMaxLength),
                Guard.NotEmpty(number, nameof(Number), NumberMaxLength),
                Guard.NotEmpty(district, nameof(District), DistrictMaxLength),
                Guard.NotEmpty(city, nameof(City), CityMaxLength),
                NormalizeState(state));
        }

        private static string NormalizeZipCode(string zipCode)
        {
            var digits = new string((zipCode ?? string.Empty).Where(char.IsAsciiDigit).ToArray());

            if (digits.Length != ZipCodeLength)
                throw new DomainValidationException(nameof(ZipCode), $"O CEP '{zipCode}' deve conter {ZipCodeLength} dígitos.");

            return digits;
        }

        private static string NormalizeState(string state)
        {
            var normalized = Guard.NotEmpty(state, nameof(State), StateLength).ToUpperInvariant();

            if (!ValidStates.Contains(normalized))
                throw new DomainValidationException(nameof(State), $"'{state}' não é uma UF válida.");

            return normalized;
        }
    }
}

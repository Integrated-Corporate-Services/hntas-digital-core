using HNTAS.Core.Api.Data.Models;
using HNTAS.Core.Api.Enums;
using HNTAS.Core.Api.Interfaces;
using HNTAS.Core.Api.Models.Ofgem;
using HNTAS.Core.Api.Services;
using Microsoft.Extensions.Logging;
using Moq;

namespace HNTAS.Digital.Core.Tests.Services
{
    public class CsvImportServiceTests
    {
        private readonly Mock<ILogger<CsvImportService>> _mockLogger;
        private readonly Mock<IOrganisationService> _mockOrganisationService;
        private readonly Mock<IHeatNetworkService> _mockHeatNetworkService;
        private readonly Mock<IUserService> _mockUserService;
        private readonly CsvImportService _sut;

        public CsvImportServiceTests()
        {
            _mockLogger = new Mock<ILogger<CsvImportService>>();
            _mockOrganisationService = new Mock<IOrganisationService>();
            _mockHeatNetworkService = new Mock<IHeatNetworkService>();
            _mockUserService = new Mock<IUserService>();
            _sut = new CsvImportService(_mockOrganisationService.Object, _mockUserService.Object, _mockHeatNetworkService.Object, _mockLogger.Object);
        }

        [Fact]
        public async Task ImportCsv_CompanyHouseNumber_HeatNetworkExist_ShouldReturnNoHeatNetworkAdded()
        {
            // Arrange
            var ofgemImportData = new List<OfgemImportData>
            {
                new OfgemImportData
                {
                    EmailId = "test",
                    OneLoginId = "test",
                    OrganisationName = "Test Org",
                    OrgStreetAddress = "123 Test St",
                    OrgTown = "Test Town",
                    OrgPostcode = "TE1 1ST",
                    PhoneNumber = "1234567890",
                    CompaniesHouseNo = "42188207",
                    DateOfRegistration = "2023-01-01",
                    HnId = "HN1000002",
                    HnName = "Test Heat Network",
                    DateOfHnRegistration = "2023-01-01",
                    RegistrationSource = "Ofgem",
                    EcStreetAddress = "456 Test St",
                    EcTown = "Test Town",
                    EcPostcode = "TE1 2ST",
                    EcLatitude = "51.5074",
                    EcLongitude = "-0.1278"
                }
            };
            _mockOrganisationService.Setup(x => x.GetByCompanyHouseNumberAsync(It.IsAny<string>()))
                .Returns(Task.FromResult(new Organisation
                {
                    OrgId = "ORG123",
                    Name = "Test Organisation",
                    CompaniesHouseNumber = "42188207",
                    RpUserId = "user123",
                }));

            _mockHeatNetworkService.Setup(x => x.GetByHnIdAsync(It.IsAny<string>()))
                .Returns(Task.FromResult(new HeatNetwork
                {
                    HnId = "HN1000002",
                    Name = "Test Heat Network",                    
                }));

            // Act
            var result = await _sut.ImportFromCsvAsync(ofgemImportData);

            // Assert
            Assert.Equal(1, result.RowsProcessed);
            Assert.Equal(0, result.HeatNetworksInserted);
        }

        [Fact]
        public async Task ImportCsv_CompanyHouseNumber_NoHeatNetwork_ShouldReturnOneHeatNetworkAdded()
        {
            // Arrange
            var ofgemImportData = new List<OfgemImportData>
            {
                new OfgemImportData
                {
                    EmailId = "test",
                    OneLoginId = "test",
                    OrganisationName = "Test Org",
                    OrgStreetAddress = "123 Test St",
                    OrgTown = "Test Town",
                    OrgPostcode = "TE1 1ST",
                    PhoneNumber = "1234567890",
                    CompaniesHouseNo = "42188207",
                    DateOfRegistration = "",
                    HnId = "HN1000002",
                    HnName = "Test Heat Network",
                    DateOfHnRegistration = "",
                    RegistrationSource = "Ofgem",
                    EcStreetAddress = "456 Test St",
                    EcTown = "Test Town",
                    EcPostcode = "TE1 2ST",
                    EcLatitude = "51.5074",
                    EcLongitude = "-0.1278"
                }
            }; _mockOrganisationService.Setup(x => x.GetByCompanyHouseNumberAsync(It.IsAny<string>()))
                .Returns(Task.FromResult(new HNTAS.Core.Api.Data.Models.Organisation
                {
                    OrgId = "ORG123",
                    Name = "Test Organisation",
                    CompaniesHouseNumber = "42188207",
                    RpUserId = "user123",
                }));
            _mockUserService.Setup(x => x.GetUserByOrgIdAsync(It.IsAny<string>())).ReturnsAsync(new User { Id = "test123", EmailId = "test@c.com" });

            // Act
            var result = await _sut.ImportFromCsvAsync(ofgemImportData);

            // Assert
            Assert.Equal(1, result.RowsProcessed);
            Assert.Equal(1, result.HeatNetworksInserted);
        }

        [Fact]
        public async Task ImportCsv_NoOrg_RpExist_NoHeatNetwork_ShouldReturnOneHeatNetworkAdded()
        {
            // Arrange
            var ofgemImportData = new List<OfgemImportData>
            {
                new OfgemImportData
                {
                    EmailId = "test",
                    OneLoginId = "test",
                    OrganisationName = "Test Org",
                    OrgStreetAddress = "123 Test St",
                    OrgTown = "Test Town",
                    OrgPostcode = "TE1 1ST",
                    PhoneNumber = "1234567890",
                    CompaniesHouseNo = "42188207",
                    DateOfRegistration = "",
                    HnId = "HN1000002",
                    HnName = "Test Heat Network",
                    DateOfHnRegistration = "",
                    RegistrationSource = "Ofgem",
                    EcStreetAddress = "456 Test St",
                    EcTown = "Test Town",
                    EcPostcode = "TE1 2ST",
                    EcLatitude = "51.5074",
                    EcLongitude = "-0.1278"
                }
            };
            _mockUserService.Setup(x => x.GetByEmailAsync(It.IsAny<string>()))
                .Returns(Task.FromResult<User?>(new User
                {
                    Roles = new List<UserRole>
                    {
                        UserRole.ResponsibleParty
                    },

                }));

            _mockOrganisationService.Setup(x => x.GetByOrgIdAsync(It.IsAny<string>()))
                .Returns(Task.FromResult(new Organisation { Name = "org1"}));

            // Act
            var result = await _sut.ImportFromCsvAsync(ofgemImportData);

            // Assert
            Assert.Equal(1, result.RowsProcessed);
            Assert.Equal(1, result.HeatNetworksInserted);
        }

        [Fact]
        public async Task ImportCsv_NoOrg_NoRp_NoHeatNetwork_ShouldReturnOneHeatNetworkAdded()
        {
            // Arrange
            var ofgemImportData = new List<OfgemImportData>
            {
                new OfgemImportData
                {
                    EmailId = "test",
                    OneLoginId = "test",
                    OrganisationName = "Test Org",
                    OrgStreetAddress = "123 Test St",
                    OrgTown = "Test Town",
                    OrgPostcode = "TE1 1ST",
                    PhoneNumber = "1234567890",
                    CompaniesHouseNo = "42188207",
                    DateOfRegistration = "",
                    HnId = "HN1000002",
                    HnName = "Test Heat Network",
                    DateOfHnRegistration = "",
                    RegistrationSource = "Ofgem",
                    EcStreetAddress = "456 Test St",
                    EcTown = "Test Town",
                    EcPostcode = "TE1 2ST",
                    EcLatitude = "51.5074",
                    EcLongitude = "-0.1278"
                }
            };
            _mockUserService.Setup(x => x.GetByEmailAsync(It.IsAny<string>()))
                .Returns(Task.FromResult<User?>(new User
                {
                    Roles = new List<UserRole>
                    {
                        UserRole.NetworkManager
                    },

                }));

            _mockOrganisationService.Setup(x => x.GetByOrgIdAsync(It.IsAny<string>()))
                .Returns(Task.FromResult(new Organisation { Name = "org1" }));

            // Act
            var result = await _sut.ImportFromCsvAsync(ofgemImportData);

            // Assert
            Assert.Equal(1, result.RowsProcessed);
            Assert.Equal(1, result.HeatNetworksInserted);
        }

        [Fact]
        public async Task ImportCsv_NoOrg_NoRp_HeatNetworkExist_ShouldReturnNoHeatNetworkAdded()
        {
            // Arrange
            var ofgemImportData = new List<OfgemImportData>
            {
                new OfgemImportData
                {
                    EmailId = "test",
                    OneLoginId = "test",
                    OrganisationName = "Test Org",
                    OrgStreetAddress = "123 Test St",
                    OrgTown = "Test Town",
                    OrgPostcode = "TE1 1ST",
                    PhoneNumber = "1234567890",
                    CompaniesHouseNo = "42188207",
                    DateOfRegistration = "2023-01-01",
                    HnId = "HN1000002",
                    HnName = "Test Heat Network",
                    DateOfHnRegistration = "2023-01-01",
                    RegistrationSource = "Ofgem",
                    EcStreetAddress = "456 Test St",
                    EcTown = "Test Town",
                    EcPostcode = "TE1 2ST",
                    EcLatitude = "51.5074",
                    EcLongitude = "-0.1278"
                }
            };
            _mockUserService.Setup(x => x.GetByEmailAsync(It.IsAny<string>()))
                .Returns(Task.FromResult<User?>(new User
                {
                    Roles = new List<UserRole>
                    {
                        UserRole.NetworkManager
                    },

                }));

            _mockOrganisationService.Setup(x => x.GetByOrgIdAsync(It.IsAny<string>()))
                .Returns(Task.FromResult(new Organisation { Name = "org1" }));

            _mockHeatNetworkService.Setup(x => x.GetByHnIdAsync(It.IsAny<string>()))
                .Returns(Task.FromResult(new HeatNetwork
                {
                    HnId = "HN1000002",
                    Name = "Test Heat Network",
                }));

            // Act
            var result = await _sut.ImportFromCsvAsync(ofgemImportData);

            // Assert
            Assert.Equal(1, result.RowsProcessed);
            Assert.Equal(0, result.HeatNetworksInserted);
        }

        [Fact]
        public async Task ImportCsv_ParserError()
        {
            // Arrange
            var ofgemImportData = new List<OfgemImportData>
            {                
            };

            // Act
            var result = await _sut.ImportFromCsvAsync(ofgemImportData);

            // Assert
            Assert.Equal(0, result.RowsProcessed);
        }
    }
}

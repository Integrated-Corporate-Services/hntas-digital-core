using HNTAS.Core.Api.Data.Models;
using HNTAS.Core.Api.Interfaces;
using HNTAS.Core.Api.Models;
using HNTAS.Core.Api.Models.Ofgem;
using MongoDB.Driver;
using System.Text;

namespace HNTAS.Core.Api.Services
{
    public class CsvImportService : ICsvImportService
    {
        private readonly IOrganisationService _organisationService;
        private readonly IUserService _userService;
        private readonly IHeatNetworkService _heatNetworkService;
        private readonly ILogger<CsvImportService> _logger;

        public CsvImportService(
            IOrganisationService organisationService,
            IUserService userService,
            IHeatNetworkService heatNetworkService,
            ILogger<CsvImportService> logger)
        {
            _organisationService = organisationService;
            _userService = userService;
            _heatNetworkService = heatNetworkService;
            _logger = logger;
        }

        public async Task<ImportResult> ImportFromCsvAsync(List<OfgemImportData> ofgemImportData)
        {
            var result = new ImportResult();
            int lineNumber = 1;
            var ofgemDataModelPostImportList = new List<OfgemDataModelPostImport>();

            foreach (var row in ofgemImportData)
            {
                lineNumber++;
                if (row == null) continue;
                if (!ValidateRow(row, lineNumber, result)) continue;
                try
                {
                    result.RowsProcessed++;
                    await ProcessNetworkCreationThroughOrgOrUserExistance(row, result, ofgemDataModelPostImportList);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error processing CSV line {Line}", lineNumber);
                    result.Errors.Add($"Line {lineNumber}: {ex.Message}");
                }
            }

            var dataForExistingOrgOrUser = ofgemDataModelPostImportList
                .Where(x => x.IsUserOrOrganisationExist)
                .GroupBy(x => x.UserEmailId)
                .Select(g => new OfgemDataModelForNotification
                {
                    UserEmailId = g.Key,
                    OrganisationId = g.First().OrganisationId,
                    OrganisationName = g.First().OrganisationName,
                    CompanyHouseNumber = g.First().CompanyHouseNumber,
                    HeatNetworkIds = g.Select(x => x.HeatNetworkId).ToList()
                }).ToList();

            var dataForNewOrgOrUser = ofgemDataModelPostImportList
                .Where(x => !x.IsUserOrOrganisationExist)
                .GroupBy(x => x.UserEmailId)
                .Select(g => new OfgemDataModelForNotification
                {
                    UserEmailId = g.Key,
                    OrganisationId = string.Empty,
                    OrganisationName = g.First().OrganisationName,
                    CompanyHouseNumber = g.First().CompanyHouseNumber,
                    HeatNetworkIds = g.Select(x => x.HeatNetworkId).ToList()
                }).ToList();

            result.DataForExistingOrgOrUser = dataForExistingOrgOrUser;
            result.DataForNewOrgOrUser = dataForNewOrgOrUser;

            return result;
        }        

        private async Task ProcessNetworkCreationThroughOrgOrUserExistance(
            OfgemImportData row,
            ImportResult result,
            List<OfgemDataModelPostImport> ofgemDataModelPostImportList            )
        {

            // Check organisation type based on presence of CompaniesHouseNo
            var orgType = !string.IsNullOrWhiteSpace(row.CompaniesHouseNo)
                ? Enums.OrganisationType.UkCompaniesHouse
                : Enums.OrganisationType.OtherUkOrganisation;

            Organisation? orgDetails = null;
            if (orgType == Enums.OrganisationType.UkCompaniesHouse)
            {
                // find if the associated OrgId is based on CompanyHouseNumber
                orgDetails = await _organisationService.GetByCompanyHouseNumberAsync(row.CompaniesHouseNo);

                // Org exists
                if (orgDetails != null)
                {
                    var userDetails = await _userService.GetUserByOrgIdAsync(orgDetails.OrgId!);
                    // Create a network and link to the org
                    await ProcessHeatNetworkAsync(row, result, ofgemDataModelPostImportList, userDetails.Id!, orgDetails.OrgId!, orgDetails.Name, userDetails.EmailId, row.CompaniesHouseNo);
                }
                else
                {
                    await ProcessNetworkCreationThroughUserExistance(row, result, ofgemDataModelPostImportList);
                }
            }
            else
            {
                await ProcessNetworkCreationThroughUserExistance(row, result, ofgemDataModelPostImportList);
            }
        }

        private async Task ProcessNetworkCreationThroughUserExistance(OfgemImportData row,
            ImportResult result,
            List<OfgemDataModelPostImport> ofgemDataModelPostImportList)
        {
            // Check with user id
            var user = await _userService.GetByEmailAsync(row.EmailId.ToLower());
            // User exists and has RP role
            if (user != null && user.Roles.Contains(Enums.UserRole.ResponsibleParty))
            {
                // Get org details for the user
                var userOrgDetails = await _organisationService.GetByOrgIdAsync(user.OrgId!);
                // Create a network and link to the user and org
                await ProcessHeatNetworkAsync(row, result, ofgemDataModelPostImportList, user.Id!, user.OrgId!, userOrgDetails.Name, row.EmailId, userOrgDetails.CompaniesHouseNumber ?? string.Empty);
            }
            else
            {
                var existingHn = await _heatNetworkService.GetByHnIdAsync(row.HnId);

                if (existingHn != null)
                {
                    _logger.LogInformation("HeatNetwork {HnId} already exists.", row.HnId);
                    return;
                }
                // Send email to user to reg their org and heat network
                var ofgemDataModelPostImport = new OfgemDataModelPostImport
                {
                    HeatNetworkId = row.HnId!,
                    OrganisationId = string.Empty,
                    OrganisationName = row.OrganisationName,
                    UserId = string.Empty,
                    UserEmailId = row.EmailId.ToLower(),
                    CompanyHouseNumber = row.CompaniesHouseNo ?? string.Empty,
                    IsUserOrOrganisationExist = false
                };

                ofgemDataModelPostImportList.Add(ofgemDataModelPostImport);

                await CreateHeatNetwork(row, null, null);
                result.HeatNetworksInserted++;
            }
        }
        private async Task ProcessHeatNetworkAsync(
            OfgemImportData row,
            ImportResult result,
            List<OfgemDataModelPostImport> ofgemDataModelPostImportList,
            string userId,
            string hntasOrgId,
            string hntasOrgName,
            string userEmailId,
            string companyHouseNumber)
        {
            var existingHn = await _heatNetworkService.GetByHnIdAsync(row.HnId);

            if (existingHn != null)
            {
                _logger.LogInformation("HeatNetwork {HnId} already exists.", row.HnId);
                return;
            }

            await CreateHeatNetwork(row, hntasOrgId, userId);
            await _organisationService.UpdateAsync(hntasOrgId, row.HnId);
            await _userService.UpdateUserNetwork(userId, row.HnId);

            var ofgemDataModelPostImport = new OfgemDataModelPostImport
            {
                HeatNetworkId = row.HnId!,
                OrganisationId = hntasOrgId,
                OrganisationName = hntasOrgName,
                UserId = userId,
                UserEmailId = userEmailId.ToLower(),
                CompanyHouseNumber = companyHouseNumber,
                IsUserOrOrganisationExist = true
            };

            ofgemDataModelPostImportList.Add(ofgemDataModelPostImport);
            result.HeatNetworksInserted++;
            _logger.LogInformation("Created HeatNetwork {HnId}.", row.HnId);
        }

        private async Task CreateHeatNetwork(OfgemImportData row, string hntasOrgId, string userId)
        {
            var newHn = new HeatNetwork
            {
                HnId = row.HnId,
                UHnId = row.HnId.Replace("HN", ""),
                OrgId = hntasOrgId,
                Name = row.HnName,
                Phase = "Operation",
                HasAddressAndPostcode = !string.IsNullOrWhiteSpace(row.EcPostcode) ? true : false,
                Address = new RegisteredAddress
                {
                    AddressLine1 = row.EcStreetAddress ?? string.Empty,
                    Town = row.EcTown ?? string.Empty,
                    Postcode = row.EcPostcode ?? string.Empty,
                    Country = "United Kingdom"
                },
                ECDetails = new ECDetails
                {
                    Latitude = ParseDecimal(row.EcLatitude),
                    Longitude = ParseDecimal(row.EcLongitude)
                },
                HeatNetworkType = Enums.HeatNetworkType.Unset,
                RegistrationSource = Enums.RegistrationSource.OFGEM,
                OfgemUserEmailId = string.IsNullOrEmpty(userId) ? row.EmailId.ToLower() : null,
                CreatedBy = userId,
                CreatedAt = ParseDate(row.DateOfHnRegistration),
                OfgemImportedDate = DateTime.UtcNow
            };

            await _heatNetworkService.CreateAsync(newHn);
        }

        private static DateTime ParseDate(string dateString)
        {
            if (string.IsNullOrWhiteSpace(dateString))
                return DateTime.UtcNow;

            return DateTime.ParseExact(
                dateString,
                new[] { "dd/MM/yyyy", "d/M/yyyy" },
                System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeUniversal);
        }

        private static decimal? ParseDecimal(string value)
        {
            return string.IsNullOrWhiteSpace(value)
                ? null
                : decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
        }

        private bool ValidateRow(OfgemImportData row, int lineNumber, ImportResult result)
        {
            var missingFields = new List<string>();

            if (string.IsNullOrWhiteSpace(row.EmailId)) missingFields.Add("EmailId");
            if (string.IsNullOrWhiteSpace(row.HnName)) missingFields.Add("HnName");

            if (!string.IsNullOrWhiteSpace(row.HnId))
            {
                var hnIdNumberPart = row.HnId?.Replace("HN", "");
                if (!string.IsNullOrWhiteSpace(hnIdNumberPart) && int.TryParse(hnIdNumberPart, out int hnIdNumber))
                {
                    if (hnIdNumber < 1 || hnIdNumber > 2000000)
                    {
                        missingFields.Add("HnId is out of expected range (HN0000001 to HN2000000)");
                    }
                }
            }
            else
            {
                missingFields.Add("HnId");
            }

            var hasOrgIdentifier = !string.IsNullOrWhiteSpace(row.CompaniesHouseNo);
            if (!hasOrgIdentifier)
            {
                missingFields.Add("Organisation details (CompaniesHouseNo or Name+Address+Postcode)");
            }

            if (missingFields.Any())
            {
                result.Errors.Add($"Line {lineNumber}: Missing required fields: {string.Join(", ", missingFields)}");
                return false;
            }

            return true;
        }
    }    

    public class OfgemDataModelPostImport
    {
        public string HeatNetworkId { get; set; } = string.Empty;
        public string OrganisationId { get; set; } = string.Empty;
        public string OrganisationName { get; set; } = string.Empty;
        public string UserId { get; set; } = string.Empty;
        public string UserEmailId { get; set; } = string.Empty;
        public string CompanyHouseNumber { get; set; } = string.Empty;
        public bool IsUserOrOrganisationExist { get; set; }
    }

    public class OfgemDataModelForNotification
    {
        public List<string> HeatNetworkIds { get; set; }
        public string OrganisationId { get; set; } = string.Empty;
        public string OrganisationName { get; set; } = string.Empty;
        public string CompanyHouseNumber { get; set; } = string.Empty;
        public string UserEmailId { get; set; } = string.Empty;
    }
}
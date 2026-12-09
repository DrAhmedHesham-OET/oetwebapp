using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Data;

/// <summary>Ads sales funnel (owner spec 1 Dec 2026, docs/ADS-FUNNEL-2026-12-01.md): admin payment alerts, guest checkout codes, Ads Landing Page Manager settings.</summary>
public partial class LearnerDbContext
{
    public DbSet<AdminPaymentAlert> AdminPaymentAlerts => Set<AdminPaymentAlert>();

    public DbSet<GuestCheckoutChallenge> GuestCheckoutChallenges => Set<GuestCheckoutChallenge>();

    public DbSet<AdsLandingSettings> AdsLandingSettingsRows => Set<AdsLandingSettings>();

    // Tutor Book "Digital edition coming soon" offer (owner brief 8 Dec 2026), migration 20270329090000_TutorBookDigitalOffer.
    public DbSet<TutorBookDigitalReservation> TutorBookDigitalReservations => Set<TutorBookDigitalReservation>();

    // Physiotherapy as an independent library (owner brief 9 Dec 2026), migration 20270331090000_PhysiotherapyVideoLibrary.
    public DbSet<LibraryMembership> LibraryMemberships => Set<LibraryMembership>();
}

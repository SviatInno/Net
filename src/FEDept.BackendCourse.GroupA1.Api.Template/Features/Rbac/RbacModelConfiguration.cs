using FEDept.BackendCourse.GroupA1.Api.Template.Users;
using Microsoft.EntityFrameworkCore;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac;

/// <summary>
/// RBAC schema. The database is the source of truth: names are unique, an action used by an explicit
/// grant cannot be removed, a granted action must belong to the grant's permission, and roles or
/// permissions in use cannot be deleted. Name format checks duplicate the API validation, so direct
/// writes cannot store a value the API would reject.
/// </summary>
public static class RbacModelConfiguration
{
    public const int NameMaxLength = 64;
    public const int DescriptionMaxLength = 500;

    /// <summary>The <c>^[a-z][a-z0-9._-]{0,63}$</c> rule for role, permission and action names.</summary>
    public const string NamePattern = "^[a-z][a-z0-9._-]{0,63}$";

    public const string RoleNameUniqueIndex = "ux_roles_name";
    public const string PermissionNameUniqueIndex = "ux_permissions_name";
    public const string GrantRolePermissionUniqueIndex = "ux_role_grants_role_id_permission_id";

    public static ModelBuilder ConfigureRbac(this ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Role>(role =>
        {
            role.ToTable("roles", t =>
                t.HasCheckConstraint("ck_roles_name", $"name ~ '{NamePattern}'"));
            role.HasKey(r => r.Id);
            role.Property(r => r.Id).HasColumnName("id").ValueGeneratedNever();
            role.Property(r => r.Name).HasColumnName("name").HasMaxLength(NameMaxLength).IsRequired();
            role.HasIndex(r => r.Name).IsUnique().HasDatabaseName(RoleNameUniqueIndex);
            role.Property(r => r.Description).HasColumnName("description").HasMaxLength(DescriptionMaxLength);
            role.Property(r => r.CreatedAt).HasColumnName("created_at");
            role.Property(r => r.UpdatedAt).HasColumnName("updated_at");
        });

        modelBuilder.Entity<Permission>(permission =>
        {
            permission.ToTable("permissions", t =>
                t.HasCheckConstraint("ck_permissions_name", $"name ~ '{NamePattern}'"));
            permission.HasKey(p => p.Id);
            permission.Property(p => p.Id).HasColumnName("id").ValueGeneratedNever();
            permission.Property(p => p.Name).HasColumnName("name").HasMaxLength(NameMaxLength).IsRequired();
            permission.HasIndex(p => p.Name).IsUnique().HasDatabaseName(PermissionNameUniqueIndex);
            permission.Property(p => p.Description).HasColumnName("description").HasMaxLength(DescriptionMaxLength);
            permission.Property(p => p.CreatedAt).HasColumnName("created_at");
            permission.Property(p => p.UpdatedAt).HasColumnName("updated_at");
            permission.HasMany(p => p.Actions)
                .WithOne()
                .HasForeignKey(a => a.PermissionId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<PermissionAction>(action =>
        {
            action.ToTable("permission_actions", t =>
                t.HasCheckConstraint("ck_permission_actions_action", $"action ~ '{NamePattern}'"));
            // The primary key makes an action unique within its permission.
            action.HasKey(a => new { a.PermissionId, a.Action });
            action.Property(a => a.PermissionId).HasColumnName("permission_id");
            action.Property(a => a.Action).HasColumnName("action").HasMaxLength(NameMaxLength);
        });

        modelBuilder.Entity<RoleGrant>(grant =>
        {
            grant.ToTable("role_grants");
            grant.HasKey(g => g.Id);
            grant.Property(g => g.Id).HasColumnName("id").ValueGeneratedNever();
            grant.Property(g => g.RoleId).HasColumnName("role_id");
            grant.Property(g => g.PermissionId).HasColumnName("permission_id");
            grant.Property(g => g.AllActions).HasColumnName("all_actions");
            grant.Property(g => g.CreatedAt).HasColumnName("created_at");
            grant.Property(g => g.UpdatedAt).HasColumnName("updated_at");

            // One grant per role and permission; also serves "grants of a role".
            grant.HasIndex(g => new { g.RoleId, g.PermissionId })
                .IsUnique()
                .HasDatabaseName(GrantRolePermissionUniqueIndex);
            // Serves "is this permission granted to any role".
            grant.HasIndex(g => g.PermissionId).HasDatabaseName("ix_role_grants_permission_id");
            // Target of the composite key from role_grant_actions.
            grant.HasAlternateKey(g => new { g.Id, g.PermissionId }).HasName("ak_role_grants_id_permission_id");

            // A role or permission with grants cannot be deleted.
            grant.HasOne<Role>()
                .WithMany()
                .HasForeignKey(g => g.RoleId)
                .OnDelete(DeleteBehavior.Restrict);
            grant.HasOne<Permission>()
                .WithMany()
                .HasForeignKey(g => g.PermissionId)
                .OnDelete(DeleteBehavior.Restrict);

            grant.HasMany(g => g.Actions)
                .WithOne()
                .HasForeignKey(a => new { a.GrantId, a.PermissionId })
                .HasPrincipalKey(g => new { g.Id, g.PermissionId })
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<RoleGrantAction>(action =>
        {
            action.ToTable("role_grant_actions");
            action.HasKey(a => new { a.GrantId, a.Action });
            action.Property(a => a.GrantId).HasColumnName("grant_id");
            action.Property(a => a.PermissionId).HasColumnName("permission_id");
            action.Property(a => a.Action).HasColumnName("action").HasMaxLength(NameMaxLength);

            // An action used by an explicit grant cannot be removed from its permission.
            action.HasOne<PermissionAction>()
                .WithMany()
                .HasForeignKey(a => new { a.PermissionId, a.Action })
                .OnDelete(DeleteBehavior.Restrict);
            action.HasIndex(a => new { a.PermissionId, a.Action }).HasDatabaseName("ix_role_grant_actions_permission_id_action");
            action.HasIndex(a => new { a.GrantId, a.PermissionId }).HasDatabaseName("ix_role_grant_actions_grant_id_permission_id");
        });

        modelBuilder.Entity<UserRole>(userRole =>
        {
            userRole.ToTable("user_roles");
            // The primary key makes an assignment unique and serves "roles of a user".
            userRole.HasKey(ur => new { ur.UserId, ur.RoleId });
            userRole.Property(ur => ur.UserId).HasColumnName("user_id");
            userRole.Property(ur => ur.RoleId).HasColumnName("role_id");
            // Serves "is this role assigned to anyone".
            userRole.HasIndex(ur => ur.RoleId).HasDatabaseName("ix_user_roles_role_id");

            userRole.HasOne<User>()
                .WithMany()
                .HasForeignKey(ur => ur.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            // A role assigned to users cannot be deleted.
            userRole.HasOne<Role>()
                .WithMany()
                .HasForeignKey(ur => ur.RoleId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<RbacPolicyState>(state =>
        {
            state.ToTable("rbac_policy_state", t =>
            {
                t.HasCheckConstraint("ck_rbac_policy_state_singleton", $"id = {RbacPolicyState.SingletonId}");
                t.HasCheckConstraint("ck_rbac_policy_state_version", "version >= 0");
            });
            state.HasKey(s => s.Id);
            state.Property(s => s.Id).HasColumnName("id").ValueGeneratedNever();
            state.Property(s => s.Version).HasColumnName("version").IsConcurrencyToken();
            state.HasData(new RbacPolicyState { Id = RbacPolicyState.SingletonId, Version = 0 });
        });

        return modelBuilder;
    }
}

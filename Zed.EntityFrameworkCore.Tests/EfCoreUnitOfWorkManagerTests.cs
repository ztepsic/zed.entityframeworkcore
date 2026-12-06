using Microsoft.EntityFrameworkCore;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Zed.EntityFrameworkCore.Test;
using Zed.EntityFrameworkCore.Tests.InitDb;
using Zed.EntityFrameworkCore.Tests.Model;

namespace Zed.EntityFrameworkCore.Tests {
    [TestFixtureSource(nameof(FixtureSources))]
    public class EfCoreUnitOfWorkManagerTests : BaseConsolidatedTest {
        public EfCoreUnitOfWorkManagerTests(Func<EfCoreTestFixture> fixtureFactory) : base(fixtureFactory) {
        }

        public static IEnumerable<TestFixtureData> FixtureSources() => GetFixtureSources();

        [Test]
        public void Start_NestedScopeRollbackThenRootCommit_CommitThrowsAndNothingIsPersisted() {
            // Arrange
            var unitOfWorkManager = EfCoreUnitOfWorkManager.Create(TestDbContext);

            // Act
            TestDelegate commit = () => {
                using var unitOfWork = unitOfWorkManager.Start();
                TestDbContext.Add(Tag.CreateBaseTag("tag1"));

                using (var nestedScope = unitOfWorkManager.Start()) {
                    TestDbContext.Add(Tag.CreateBaseTag("tag2"));
                    nestedScope.Rollback();
                }

                TestDbContext.Add(Tag.CreateBaseTag("tag3"));
                unitOfWork.Commit();
            };

            // Assert
            Assert.Throws<InvalidOperationException>(commit);
            TestDbContext.ChangeTracker.Clear();
            Assert.That(TestDbContext.Tags.Count(), Is.Zero);
        }

        [Test]
        public async Task StartAsync_NestedScopeRollbackThenRootCommit_CommitThrowsAndNothingIsPersisted() {
            // Arrange
            var unitOfWorkManager = EfCoreUnitOfWorkManager.Create(TestDbContext);

            // Act
            AsyncTestDelegate commit = async () => {
                await using var unitOfWork = await unitOfWorkManager.StartAsync();
                TestDbContext.Add(Tag.CreateBaseTag("tag1"));

                await using (var nestedScope = await unitOfWorkManager.StartAsync()) {
                    TestDbContext.Add(Tag.CreateBaseTag("tag2"));
                    await nestedScope.RollbackAsync();
                }

                await unitOfWork.CommitAsync();
            };

            // Assert
            Assert.ThrowsAsync<InvalidOperationException>(commit);
            TestDbContext.ChangeTracker.Clear();
            Assert.That(await TestDbContext.Tags.CountAsync(), Is.Zero);
        }

        [Test]
        public void Start_NestedScopeRollbackWithExplicitTransaction_CommitThrowsAndNothingIsPersisted() {
            // Arrange
            var unitOfWorkManager = EfCoreUnitOfWorkManager.CreateWithExplicitTransaction(TestDbContext);

            // Act
            TestDelegate commit = () => {
                using var unitOfWork = unitOfWorkManager.Start();
                TestDbContext.Add(Tag.CreateBaseTag("tag1"));
                TestDbContext.SaveChanges();

                using (var nestedScope = unitOfWorkManager.Start()) {
                    TestDbContext.Add(Tag.CreateBaseTag("tag2"));
                    TestDbContext.SaveChanges();
                    nestedScope.Rollback();
                }

                unitOfWork.Commit();
            };

            // Assert
            Assert.Throws<InvalidOperationException>(commit);
            TestDbContext.ChangeTracker.Clear();
            Assert.That(TestDbContext.Tags.Count(), Is.Zero);
        }

        [Test]
        public void Start_NestedScopeAfterNestedRollback_Throws() {
            // Arrange
            var unitOfWorkManager = EfCoreUnitOfWorkManager.Create(TestDbContext);
            using var unitOfWork = unitOfWorkManager.Start();

            using (var nestedScope = unitOfWorkManager.Start()) {
                nestedScope.Rollback();
            }

            // Act & Assert
            Assert.Throws<InvalidOperationException>(() => unitOfWorkManager.Start());
        }

        [Test]
        public void Start_NestedScopeDisposedWithoutCommit_RootCommitPersistsAllChanges() {
            // Arrange
            var unitOfWorkManager = EfCoreUnitOfWorkManager.Create(TestDbContext);

            // Act
            using (var unitOfWork = unitOfWorkManager.Start()) {
                TestDbContext.Add(Tag.CreateBaseTag("tag1"));

                using (var nestedScope = unitOfWorkManager.Start()) {
                    TestDbContext.Add(Tag.CreateBaseTag("tag2"));
                }

                unitOfWork.Commit();
            }

            // Assert
            TestDbContext.ChangeTracker.Clear();
            Assert.That(TestDbContext.Tags.Count(), Is.EqualTo(2));
        }

        [Test]
        public void Start_UnitOfWorkAfterRolledBackUnitOfWork_CommitPersists() {
            // Arrange
            var unitOfWorkManager = EfCoreUnitOfWorkManager.Create(TestDbContext);

            using (var unitOfWork = unitOfWorkManager.Start()) {
                using (var nestedScope = unitOfWorkManager.Start()) {
                    TestDbContext.Add(Tag.CreateBaseTag("tag1"));
                    nestedScope.Rollback();
                }
            }

            // Act
            using (var unitOfWork = unitOfWorkManager.Start()) {
                TestDbContext.Add(Tag.CreateBaseTag("tag2"));
                unitOfWork.Commit();
            }

            // Assert
            TestDbContext.ChangeTracker.Clear();
            Assert.That(TestDbContext.Tags.Count(), Is.EqualTo(1));
        }

        [Test]
        public async Task StartAsync_CommitFollowedByRollbackInSingleScope_OnlyCommittedChangePersists() {
            // Arrange
            Tag tag1 = Tag.CreateBaseTag("tag1");
            Tag tag2 = Tag.CreateBaseTag("tag2");
            Tag result1;
            Tag result2;

            // Act
            var unitOfWorkManager = EfCoreUnitOfWorkManager.Create(TestDbContext);
            using (var unitOfWork = await unitOfWorkManager.StartAsync()) {
                TestDbContext.Add(tag1);
                await unitOfWork.CommitAsync();

                TestDbContext.Add(tag2);
                await unitOfWork.RollbackAsync();

            }

            using (var unitOfWork = unitOfWorkManager.Start()) {
                result1 = TestDbContext.Tags.Find(1)!;
                result2 = TestDbContext.Tags.Find(2)!;
            }

            // Assert
            using (Assert.EnterMultipleScope()) {
                Assert.That(result1, Is.Not.Null);
                Assert.That(result1, Is.EqualTo(tag1));

                Assert.That(result2, Is.Null);
            }

        }

        // Regression: once the first root scope is disposed, the manager still hands out
        // dependent scopes, and a dependent scope in implicit mode never saves on Commit.
        [Test]
        public void Start_TwoSequentialUnitsOfWork_BothChangesArePersisted() {
            // Arrange
            var unitOfWorkManager = EfCoreUnitOfWorkManager.Create(TestDbContext);

            // Act
            using (var unitOfWork = unitOfWorkManager.Start()) {
                TestDbContext.Add(Tag.CreateBaseTag("tag1"));
                unitOfWork.Commit();
            }

            using (var unitOfWork = unitOfWorkManager.Start()) {
                TestDbContext.Add(Tag.CreateBaseTag("tag2"));
                unitOfWork.Commit();
            }

            // Assert
            TestDbContext.ChangeTracker.Clear();
            Assert.That(TestDbContext.Tags.Count(), Is.EqualTo(2));
        }

        [Test]
        public async Task StartAsync_TwoSequentialUnitsOfWork_BothChangesArePersisted() {
            // Arrange
            var unitOfWorkManager = EfCoreUnitOfWorkManager.Create(TestDbContext);

            // Act
            using (var unitOfWork = await unitOfWorkManager.StartAsync()) {
                TestDbContext.Add(Tag.CreateBaseTag("tag1"));
                await unitOfWork.CommitAsync();
            }

            using (var unitOfWork = await unitOfWorkManager.StartAsync()) {
                TestDbContext.Add(Tag.CreateBaseTag("tag2"));
                await unitOfWork.CommitAsync();
            }

            // Assert
            TestDbContext.ChangeTracker.Clear();
            Assert.That(TestDbContext.Tags.Count(), Is.EqualTo(2));
        }

        [Test]
        public void Start_NestedScopeInSecondUnitOfWork_RootRollbackDiscardsNestedChanges() {
            // Arrange
            var unitOfWorkManager = EfCoreUnitOfWorkManager.Create(TestDbContext);

            using (var unitOfWork = unitOfWorkManager.Start()) {
                TestDbContext.Add(Tag.CreateBaseTag("tag1"));
                unitOfWork.Commit();
            }

            // Act
            using (var unitOfWork = unitOfWorkManager.Start()) {
                TestDbContext.Add(Tag.CreateBaseTag("tag2"));

                using (var nestedScope = unitOfWorkManager.Start()) {
                    TestDbContext.Add(Tag.CreateBaseTag("tag3"));
                    nestedScope.Commit();
                }

                unitOfWork.Rollback();
            }

            // Assert
            TestDbContext.ChangeTracker.Clear();
            Assert.That(TestDbContext.Tags.Count(), Is.EqualTo(1));
        }

        [Test]
        public void Start_TwoSequentialUnitsOfWorkWithExplicitTransaction_BothChangesArePersisted() {
            // Arrange
            var unitOfWorkManager = EfCoreUnitOfWorkManager.CreateWithExplicitTransaction(TestDbContext);

            // Act
            using (var unitOfWork = unitOfWorkManager.Start()) {
                TestDbContext.Add(Tag.CreateBaseTag("tag1"));
                unitOfWork.Commit();
            }

            using (var unitOfWork = unitOfWorkManager.Start()) {
                TestDbContext.Add(Tag.CreateBaseTag("tag2"));
                unitOfWork.Commit();
            }

            // Assert
            TestDbContext.ChangeTracker.Clear();
            Assert.That(TestDbContext.Tags.Count(), Is.EqualTo(2));
        }

    }
}

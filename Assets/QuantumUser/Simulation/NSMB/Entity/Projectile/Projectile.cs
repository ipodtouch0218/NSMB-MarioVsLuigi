using Photon.Deterministic;

namespace Quantum {
    public unsafe partial struct Projectile {

        public void Initialize(Frame f, EntityRef thisEntity, EntityRef owner, FPVector2 spawnpoint, bool right) {
            var asset = f.FindAsset(Asset);
            var transform = f.Unsafe.GetPointer<Transform2D>(thisEntity);
            var physicsObject = f.Unsafe.GetPointer<PhysicsObject>(thisEntity);

            // Vars
            Owner = owner;
            FacingRight = right;

            // Speed
            Speed = asset.Speed;
            physicsObject->Gravity = asset.Gravity;
            if (asset.InheritShooterVelocity
                && f.Unsafe.TryGetPointer(owner, out PhysicsObject* ownerPhysicsObject)
                // Moving in same direction
                && FPMath.Sign(ownerPhysicsObject->Velocity.X) == 1 == FacingRight) { 

                Speed += FPMath.Abs(ownerPhysicsObject->Velocity.X / 3);
            }

            if (asset.LockTo45Degrees) {
                physicsObject->TerminalVelocity = -Speed;
            }

            // Physics
            transform->Position = spawnpoint;
            physicsObject->Velocity = new(Speed * (FacingRight ? 1 : -1), -Speed);
        }

        public void InitializeHammer(Frame f, EntityRef thisEntity, EntityRef owner, FPVector2 spawnpoint, bool right, bool playerHoldingUp) {
            var asset = f.FindAsset(Asset);
            var transform = f.Unsafe.GetPointer<Transform2D>(thisEntity);
            var physicsObject = f.Unsafe.GetPointer<PhysicsObject>(thisEntity);

            // Vars
            Owner = owner;
            FacingRight = right;

            // Initial Velocity
            FPVector2 velocity = playerHoldingUp ? new FPVector2(FP.FromString("3.8822"), FP.FromString("14.4888")) : new FPVector2(FP.FromString("6.25"), FP.FromString("7.5"));
            Speed = velocity.X;
            
            // Apply
            transform->Position = spawnpoint;
            physicsObject->Velocity = velocity;
            physicsObject->Gravity = FPVector2.Up * (playerHoldingUp ? FP.FromString("-37.512") : FP.FromString("-28.125"));
        }

        public void InitializeBoomerang(Frame f, EntityRef thisEntity, EntityRef owner, FPVector2 spawnpoint, bool right) {
            var asset = f.FindAsset(Asset);
            var transform = f.Unsafe.GetPointer<Transform2D>(thisEntity);
            var physicsObject = f.Unsafe.GetPointer<PhysicsObject>(thisEntity);

            // Vars
            Owner = owner;
            FacingRight = right;

            // Speed
            Speed = asset.Speed;
            physicsObject->Gravity = asset.Gravity;
            if (asset.InheritShooterVelocity
                && f.Unsafe.TryGetPointer(owner, out PhysicsObject* ownerPhysicsObject)
                // Moving in same direction
                && FPMath.Sign(ownerPhysicsObject->Velocity.X) == 1 == FacingRight) { 

                Speed += FPMath.Abs(ownerPhysicsObject->Velocity.X / 3);
            }

            // Physics
            Combo = 0; // There are 4 phases for Boomerang: 0 = going, 1 = pause, 2 = return, 3 = overshoot.
            Frame = 0; // Lifetime counter
            OvershootFrames = 20; // Length of the next overshoot, halves after every overshoot
            transform->Position = spawnpoint;
            // This is needed for Boomerang to descend equally as fast as ascending
            physicsObject->TerminalVelocity = -asset.Speed;
            physicsObject->Velocity = new(Speed * (FacingRight ? 1 : -1), 0);
        }

        public void UpdateBoomerang(Frame f, EntityRef thisEntity, PhysicsObject* physicsObject, VersusStageData stage) {
            var asset = f.FindAsset(Asset);

            if (!f.Exists(thisEntity) || f.DestroyPending(thisEntity)) {
                return;
            }

            Frame++;

            if (Combo == 0) {
                if (Frame >= 20) {
                    Combo = 1;
                    Frame = 0;
                } 
            } else if (Combo == 1) {
                Speed = asset.Speed * (10 - Frame) / 10;
                physicsObject->Velocity.Y = FPMath.Clamp(physicsObject->Velocity.Y, -Speed / 2, Speed / 2);
                if (Frame >= 10) {
                    Combo = 2;
                    Frame = 0;
                }
            } else {
                Speed = Combo == 3 || Frame >= 10 ? asset.Speed : asset.Speed * Frame / 10;

                if (!f.Unsafe.TryGetPointer(thisEntity, out Transform2D* transform) || !f.Unsafe.TryGetPointer(thisEntity, out PhysicsCollider2D* collider)) {
                    return;
                }

                // Touching the owner despawns it
                var hits = f.Physics2D.OverlapShape(transform->Position, 0, collider->Shape, f.Context.PlayerOnlyMask);
                for (int i = 0; i < hits.Count; i++) {
                    if (hits[i].Entity == Owner) {
                        ProjectileSystem.Destroy(f, thisEntity, ParticleEffect.None);
                        return;
                    }
                }

                physicsObject->Gravity = FPVector2.Zero;

                // Keep going up/down while the owner is above/below, slow down otherwise
                if (physicsObject->Velocity.Y != 0) {
                    int direction = physicsObject->Velocity.Y > 0 ? 1 : -1;
                    FP speedY = FPMath.Abs(physicsObject->Velocity.Y);

                    if (CheckOwnerHeight(f, thisEntity) == direction) {
                        speedY = FPMath.Min(speedY + asset.Speed / 20, Speed / 2);
                    } else {
                        speedY = FPMath.Max(speedY - asset.Speed / 40, 0);
                    }
                    physicsObject->Velocity.Y = speedY * direction;
                }

                if (Combo == 3) {
                    // Fly past the owner, then hover
                    if (Frame >= OvershootFrames) {
                        OvershootFrames /= 2;
                        Combo = 1;
                        Frame = 0;
                    }
                    return;
                }

                if (Frame == 1) {
                    physicsObject->Velocity.Y = Speed / 2 * CheckOwnerHeight(f, thisEntity);
                }

                if (f.Unsafe.TryGetPointer(Owner, out Transform2D* ownerTransform) && f.Unsafe.TryGetPointer(Owner, out PhysicsCollider2D* ownerCollider)) {
                    FPVector2 ownerCenter = ownerTransform->Position + ownerCollider->Shape.Centroid + new FPVector2(0, ownerCollider->Shape.Box.Extents.Y / 2);
                    QuantumUtils.UnwrapWorldLocations(stage, transform->Position, ownerCenter, out _, out FPVector2 closestOwner);
                    FP distanceX = closestOwner.X - transform->Position.X;

                    if (FPMath.Abs(distanceX) > Speed * f.DeltaTime) {
                        // Track owner's X position
                        FacingRight = distanceX > 0;
                    } else if (OvershootFrames < 5) {
                        // No overshoot left, home to the owner
                        physicsObject->Velocity = (closestOwner - transform->Position).Normalized * Speed;
                        return;
                    } else {
                        // Reached owner's X, overshoot
                        Combo = 3;
                        Frame = 0;
                        physicsObject->Velocity.Y = Speed / 2 * CheckOwnerHeight(f, thisEntity);
                    }
                }

                physicsObject->Velocity.X = Speed * (FacingRight ? 1 : -1);
            }
        }

        // 1 = owner above, -1 = below, 0 = same height
        private int CheckOwnerHeight(Frame f, EntityRef thisEntity) {
            if (!f.Unsafe.TryGetPointer(thisEntity, out Transform2D* transform)
                || !f.Unsafe.TryGetPointer(thisEntity, out PhysicsCollider2D* collider)
                || !f.Unsafe.TryGetPointer(Owner, out Transform2D* ownerTransform)
                || !f.Unsafe.TryGetPointer(Owner, out PhysicsCollider2D* ownerCollider)) {
                return 0;
            }

            FP diff = (ownerTransform->Position.Y + ownerCollider->Shape.Centroid.Y) - (transform->Position.Y + collider->Shape.Centroid.Y);
            FP threshold = ownerCollider->Shape.Box.Extents.Y + collider->Shape.Box.Extents.Y;

            if (diff > threshold) {
                return 1;
            } else if (diff < -threshold) {
                return -1;
            }
            return 0;
        }
    }
}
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
            Combo = 0; // Phases. 0 = going, 1 = pause, 2 = return, 3 = overshoot
            Frame = 0; // Lifetime counter
            OvershootFrames = 20;

            // Speed
            Speed = asset.Speed;
            if (asset.InheritShooterVelocity
                && f.Unsafe.TryGetPointer(owner, out PhysicsObject* ownerPhysicsObject)
                // Moving in same direction
                && FPMath.Sign(ownerPhysicsObject->Velocity.X) == 1 == FacingRight) {

                Speed += FPMath.Abs(ownerPhysicsObject->Velocity.X / 3);
            }

            // Physics
            transform->Position = spawnpoint;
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
                // Slow down for 10 frames
                Speed = asset.Speed * (10 - Frame) / 10;
                physicsObject->Velocity.Y = FPMath.Clamp(physicsObject->Velocity.Y, -Speed / 2, Speed / 2);

                if (Frame >= 10) {
                    Combo = 2;
                    Frame = 0;
                }
            } else {
                // Speed up for 10 frames, or full speed during overshoot
                Speed = (Combo == 3 || Frame >= 10)
                    ? asset.Speed
                    : asset.Speed * Frame / 10;

                var transform = f.Unsafe.GetPointer<Transform2D>(thisEntity);
                var collider = f.Unsafe.GetPointer<PhysicsCollider2D>(thisEntity);

                // Touching the owner despawns it
                var hits = f.Physics2D.OverlapShape(transform->Position, 0, collider->Shape, f.Context.PlayerOnlyMask);
                for (int i = 0; i < hits.Count; i++) {
                    if (hits[i].Entity == Owner) {
                        ProjectileSystem.Destroy(f, thisEntity, ParticleEffect.None);
                        return;
                    }
                }

                // GRAB the owner
                f.Unsafe.TryGetPointer(Owner, out Transform2D* ownerTransform);
                f.Unsafe.TryGetPointer(Owner, out PhysicsCollider2D* ownerCollider);
                bool hasOwner = ownerTransform != null && ownerCollider != null;
                // He exists so let's CompareHeight (Did you see what i did there? :D)
                int ownerHeight = hasOwner ? CompareHeight(transform, collider, ownerTransform, ownerCollider) : 0;

                if (Frame == 1) {
                    // Move up/down at a wide diagonal if the owner was detected above/below. Move straight otherwise
                    physicsObject->Velocity.Y = Speed / 2 * ownerHeight;
                }

                // Keep moving up/down while the owner is above/below, slow down otherwise
                if (physicsObject->Velocity.Y != 0) {
                    int direction = physicsObject->Velocity.Y > 0 ? 1 : -1;
                    FP speedY = FPMath.Abs(physicsObject->Velocity.Y);

                    if (ownerHeight == direction) {
                        // Ease in
                        speedY = FPMath.Min(speedY + asset.Speed / 20, Speed / 2);
                    } else {
                        // Owner changed heights: slow down vertically for 25 frames until 0
                        speedY = FPMath.Max(speedY - asset.Speed / 50, 0);
                    }
                    physicsObject->Velocity.Y = speedY * direction;
                }

                // Overshoot phase
                if (Combo == 3) {
                    // Fly past the owner, then go back to pause phase (1)
                    if (Frame >= OvershootFrames) {
                        // Halves after every overshoot
                        OvershootFrames /= 2;
                        Combo = 1;
                        Frame = 0;
                    }
                    return;
                }

                if (hasOwner) {
                    FPVector2 ownerCenter = ownerTransform->Position + ownerCollider->Shape.Centroid + new FPVector2(0, ownerCollider->Shape.Box.Extents.Y / 2);
                    QuantumUtils.UnwrapWorldLocations(stage, transform->Position, ownerCenter, out _, out FPVector2 closestOwner);
                    FP distanceX = closestOwner.X - transform->Position.X;

                    if (FPMath.Abs(distanceX) > Speed * f.DeltaTime) {
                        // Track the owner's X position
                        FacingRight = distanceX > 0;
                    } else if (OvershootFrames < 5) {
                        // No overshoot left, home to the owner
                        physicsObject->Velocity = (closestOwner - transform->Position).Normalized * Speed;
                        return;
                    } else {
                        // Reached the owner's X, overshoot
                        Combo = 3;
                        Frame = 0;
                        physicsObject->Velocity.Y = Speed / 2 * ownerHeight;
                    }
                }
                physicsObject->Velocity.X = Speed * (FacingRight ? 1 : -1);
            }
        }

        private static int CompareHeight(Transform2D* transform, PhysicsCollider2D* collider,
            Transform2D* ownerTransform, PhysicsCollider2D* ownerCollider) {

            // Hitboxes don't overlap vertically
            FP diff = (ownerTransform->Position.Y + ownerCollider->Shape.Centroid.Y) - (transform->Position.Y + collider->Shape.Centroid.Y);
            FP threshold = ownerCollider->Shape.Box.Extents.Y + collider->Shape.Box.Extents.Y;

            // -1 = owner below, 0 = same height and 1 = owner above
            if (diff > threshold) {
                return 1;
            } else if (diff < -threshold) {
                return -1;
            }
            return 0;
        }
    }
}
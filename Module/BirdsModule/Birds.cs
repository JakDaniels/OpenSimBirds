/*
 * Copyright (c) Contributors, https://github.com/jonc/osbirds
 * See CONTRIBUTORS.TXT for a full list of copyright holders.
 *
 * Redistribution and use in source and binary forms, with or without
 * modification, are permitted provided that the following conditions are met:
 *     * Redistributions of source code must retain the above copyright
 *       notice, this list of conditions and the following disclaimer.
 *     * Redistributions in binary form must reproduce the above copyright
 *       notice, this list of conditions and the following disclaimer in the
 *       documentation and/or other materials provided with the distribution.
 *     * Neither the name of the OpenSimulator Project nor the
 *       names of its contributors may be used to endorse or promote products
 *       derived from this software without specific prior written permission.
 *
 * THIS SOFTWARE IS PROVIDED BY THE DEVELOPERS ``AS IS'' AND ANY
 * EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE IMPLIED
 * WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE
 * DISCLAIMED. IN NO EVENT SHALL THE CONTRIBUTORS BE LIABLE FOR ANY
 * DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES
 * (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES;
 * LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND
 * ON ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT
 * (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE OF THIS
 * SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
 */
using System;
using System.Collections.Generic;
using log4net;
using OpenMetaverse;

namespace OpenSimBirds.Module.BirdsModule
{
	public class Bird
	{
		private static readonly ILog m_log = LogManager.GetLogger (System.Reflection.MethodBase.GetCurrentMethod ().DeclaringType);
		private readonly string m_id;

		private Vector3 m_loc;
		private Vector3 m_vel;
		private Vector3 m_acc;
		private float m_heading = float.NaN;	// last direction of travel seen from above, radians
		// one shared, thread-safe generator: birds made in the same tick no longer share a seed (and the same "random" choices)
		private static Random m_rndnums => Random.Shared;

		private readonly FlockingModel m_model;
		private readonly FlowMap m_flowMap;
        private readonly int m_regionX;
        private readonly int m_regionY;
        private readonly int m_regionZ;
		
		/// <summary>
		/// Initializes a new instance of the <see cref="OpenSimBirds.Module.BirdsModule.Bird"/> class.
		/// </summary>
		/// <param name='l'>
		/// L. the initial position of this bird
		/// </param>
		/// <param name='ms'>
		/// Ms. max speed this bird can attain
		/// </param>
		/// <param name='mf'>
		/// Mf. max force / acceleration this bird can extert
		/// </param>
		public Bird (string id, FlockingModel model, FlowMap flowMap)
		{
			m_id = id;
			m_acc = Vector3.Zero;
			// each component in [-1, 1): Next(-1, 1) only ever gave -1 or 0, so every bird started heading south-west and down
			m_vel = new Vector3 (RandomComponent (), RandomComponent (), RandomComponent ());
			m_model = model;
			m_flowMap = flowMap;
            m_regionX = m_flowMap.LengthX;
            m_regionY = m_flowMap.LengthY;
            m_regionZ = m_flowMap.LengthZ;
		}
		      
		private static float RandomComponent ()
		{
			return (float)(m_rndnums.NextDouble () * 2.0 - 1.0);
		}

		public Vector3 Location {
			get { return m_loc;}
			set { m_loc = value; }
		}

		public Vector3 Velocity {
			get { return m_vel;}
		}
		
		public String Id {
			get {return m_id;}
		}
		
		/// <summary>
		/// Moves our bird in the scene relative to the rest of the flock.
		/// </summary>
		/// <param name='birds'>
		/// Birds. all the other chaps in the scene
		/// </param>
		public void MoveInSceneRelativeToFlock (List<Bird> birds)
		{
			// we would like to stay with our mates
			Flock (birds);

			// and to turn away from the edges of the flying space before we reach them
			StayWithinBounds ();

			// our first priority is to not hurt ourselves
			AvoidObstacles ();
			
			// then we want to avoid any threats
			//		this not implemented yet
			
			
			// ok so we worked our where we want to go, so ...
			UpdatePositionInScene ();
			
		}

		/// <summary>
		/// Move within our flock
		/// 
		/// We accumulate a new acceleration each time based on three rules
		/// these are:
		/// our separation from our closest neighbours,
		/// our desire to keep travelling within the local flock,
		/// our desire to move towards the flock centre
		/// 
		/// </summary>
		void Flock (List<Bird> birds)
		{
	
			// calc the force vectors on this bird 		
			Vector3 sep = Separate (birds);   // Separation
			Vector3 ali = Align (birds);      // Alignment
			Vector3 coh = Cohesion (birds);   // Cohesion
			
			// Arbitrarily weight these forces
			//TODO: expose these consts		
			sep *= 1.5f; //.mult(1.5);
			//ali.mult(1.0);
			ali *= 1.0f;
			//coh.mult(1.0);
			coh *= 1.0f;
			
			// Add the force vectors to the current acceleration of the bird
			//acc.add(sep);
			m_acc += sep;
			//acc.add(ali);
			m_acc += ali;
			//acc.add(coh);
			m_acc += coh;
		}
		

		/// <summary>
		/// Method to update our location within the scene.
		/// update our location in the world based on our 
		/// current location, velocity and acceleration
		/// taking into account our max speed
		/// 
		/// </summary> 
		void UpdatePositionInScene ()
		{
			// Update velocity
			//vel.add(acc);
			m_vel += m_acc;
			// Limit speed
			//m_vel.limit(maxspeed);
			m_vel = BirdsUtil.Limit (m_vel, m_model.MaxSpeed);
			KeepFlyingForwards ();
			m_loc += m_vel;
			// Reset accelertion to 0 each cycle
			m_acc *= 0.0f;
		}
		
		/// <summary>
		/// Birds fly forwards: keep at least half the maximum speed across the ground, along the current
		/// heading, and climb or dive no steeper than 45 degrees (the body's pitch limit). Without this a bird
		/// that lost its sideways speed away from the flock flew straight up and down between the water and
		/// the maximum height, since only the up/down part of its speed was ever pushed.
		/// </summary>
		void KeepFlyingForwards ()
		{
			float horizontal = MathF.Sqrt (m_vel.X * m_vel.X + m_vel.Y * m_vel.Y);
			if (horizontal > 1e-4f)
				m_heading = MathF.Atan2 (m_vel.Y, m_vel.X);
			else if (float.IsNaN (m_heading))
				m_heading = (float)(m_rndnums.NextDouble () * 2.0 * Math.PI);

			float minHorizontal = m_model.MaxSpeed * 0.5f;
			if (horizontal < minHorizontal) {
				m_vel.X = MathF.Cos (m_heading) * minHorizontal;
				m_vel.Y = MathF.Sin (m_heading) * minHorizontal;
				horizontal = minHorizontal;
			}
			// |climb| <= horizontal speed is 45 degrees; the total stays within MaxSpeed
			m_vel.Z = Math.Clamp (m_vel.Z, -horizontal, horizontal);
		}

		/// <summary>
		/// Seek the specified target. Move into that flock
		/// Accelerate us towards where we want to go
		/// </summary>
		/// <param name='target'>
		/// Target. the position within the flock we would like to achieve
		/// </param>
		void Seek (Vector3 target)
		{
			m_acc += Steer (target, false);
		}
		
		/// <summary>
		/// Arrive the specified target. Slow us down, as we are almost there
		/// </summary>
		/// <param name='target'>
		/// Target. the flock we would like to think ourselves part of
		/// </param>
		void Arrive (Vector3 target)
		{
			m_acc += Steer (target, true);
		}

		/// A method that calculates a steering vector towards a target
		/// Takes a second argument, if true, it slows down as it approaches the target
		Vector3 Steer (Vector3 target, bool slowdown)
		{
			Vector3 steer;  // The steering vector
			Vector3 desired = Vector3.Subtract(target, m_loc);  // A vector pointing from the location to the target
			float d = desired.Length (); // Distance from the target is the magnitude of the vector
			// If the distance is greater than 0, calc steering (otherwise return zero vector)
			if (d > 0) {
				// Normalize desired
				desired.Normalize ();
				// Two options for desired vector magnitude (1 -- based on distance, 2 -- maxspeed)
				if ((slowdown) && (d < 100.0f)) { 
					desired *= (m_model.MaxSpeed * (d / 100.0f)); // This damping is somewhat arbitrary
				} else { 
					desired *= m_model.MaxSpeed;
				}
				// Steering = Desired minus Velocity
				//steer = target.sub(desired,m_vel);
				steer = Vector3.Subtract (desired, m_vel);
				//steer.limit(maxforce);  // Limit to maximum steering force
				steer = BirdsUtil.Limit (steer, m_model.MaxForce);
			} else {
				steer = Vector3.Zero;
			}
			return steer;
		}

		
		/// <summary>
		/// Borders this instance.
		/// if we get too close wrap us around 
		/// CHANGE THIS to navigate away from whatever it is we are too close to
		/// </summary>
		private static int s_avoidHits = 0;

		void AvoidObstacles ()
		{
			// already inside something (a prim or linkset box, the terrain, the water, above the maximum
			// height)? Every way out would look blocked and the bird would jiggle on the spot, so fly on
			// through - birds are phantom - climbing unless near the top, until clear
			if( m_flowMap.IsWithinObstacle( m_loc ) ) {
				if (m_loc.Z < m_regionZ - m_model.Tolerance)
					m_vel.Z = MathF.Max (m_vel.Z, m_model.MaxSpeed * 0.5f);
				return;
			}

			//look tolerance metres ahead
			Vector3 normVel = Vector3.Normalize(in m_vel);
			Vector3 inFront = m_loc + Vector3.Multiply(normVel, m_model.Tolerance);
			if( m_flowMap.WouldHitObstacle( m_loc, inFront ) ) {
				int hits = System.Threading.Interlocked.Increment(ref s_avoidHits);
				if (m_model.Debug && (hits <= 5 || hits % 200 == 0))
					m_log.InfoFormat("[OpenSimBirds]: AvoidObstacles triggered (count={0}) bird={1} loc={2} inFront={3}", hits, m_id, m_loc, inFront);
				AdjustVelocityToAvoidObstacles ();
			}
		}

		/// <summary>
		/// Steer gently back towards the middle when within a margin of the region border (X, Y) or of the
		/// lowest and highest flying heights, so birds curve away instead of hitting an invisible wall.
		/// </summary>
		void StayWithinBounds ()
		{
			float margin = MathF.Max (m_model.Tolerance * 2f, 10f);
			float border = m_flowMap.Border;
			Vector3 desired = m_vel;
			bool steer = false;

			if (m_loc.X < border + margin) { desired.X = m_model.MaxSpeed; steer = true; }
			else if (m_loc.X > m_regionX - border - margin) { desired.X = -m_model.MaxSpeed; steer = true; }
			if (m_loc.Y < border + margin) { desired.Y = m_model.MaxSpeed; steer = true; }
			else if (m_loc.Y > m_regionY - border - margin) { desired.Y = -m_model.MaxSpeed; steer = true; }
			if (m_loc.Z < FlowMap.MinHeight + margin) { desired.Z = m_model.MaxSpeed * 0.5f; steer = true; }
			else if (m_loc.Z > m_regionZ - margin) { desired.Z = -m_model.MaxSpeed * 0.5f; steer = true; }

			if (steer) {
				desired = BirdsUtil.Limit (desired, m_model.MaxSpeed);
				// weighted above the flocking rules (separation is 1.5) so the edges win
				m_acc += BirdsUtil.Limit (desired - m_vel, m_model.MaxForce) * 2f;
			}
		}

		/// <summary>
		/// Something is ahead: turn left or right by growing angles (30 degrees at a time, either side, up to
		/// turning round), staying close to level, then try climbing or diving, and only then fall back to
		/// pointing away from the nearest edge. Adding random whole-number steps to every axis, as before,
		/// made most swerves a steep climb or dive, so birds bounced up and down.
		/// </summary>
		void AdjustVelocityToAvoidObstacles ()
		{
			float speed = MathF.Max (m_vel.Length (), m_model.MaxSpeed * 0.5f);
			float heading = MathF.Abs (m_vel.X) + MathF.Abs (m_vel.Y) > 1e-4f
				? MathF.Atan2 (m_vel.Y, m_vel.X)
				: (float)(m_rndnums.NextDouble () * 2.0 * Math.PI);
			float climb = m_vel.Length () > 1e-4f ? m_vel.Z / m_vel.Length () : 0f;
			int side = m_rndnums.Next (2) == 0 ? 1 : -1;

			for (int k = 1; k <= 6; k++) {
				for (int s = 0; s < 2; s++) {
					float angle = heading + (s == 0 ? side : -side) * k * (MathF.PI / 6f);
					float z = Math.Clamp (climb * 0.5f + (float)(m_rndnums.NextDouble () * 0.2 - 0.1), -0.4f, 0.4f);
					if (TrySwerve (new Vector3 (MathF.Cos (angle), MathF.Sin (angle), z), speed))
						return;
				}
			}

			// nothing level is clear: climb or dive, preferring whichever leads towards the middle height
			float up = m_loc.Z < (FlowMap.MinHeight + m_regionZ) / 2f ? 1f : -1f;
			// 45 degrees, the steepest KeepFlyingForwards allows
			Vector3 ahead = new (MathF.Cos (heading), MathF.Sin (heading), 0f);
			if (TrySwerve (ahead + new Vector3 (0f, 0f, up), speed) ||
				TrySwerve (ahead + new Vector3 (0f, 0f, -up), speed))
				return;

			// boxed in: point each axis away from any edge we are near (not a flip, which could point us
			// straight back out and trap us), otherwise turn round - where we came from was clear
			float border = m_flowMap.Border;	// read each time: birds-border can change it
			float near = m_model.Tolerance;
			float minSpeed = m_model.MaxSpeed * 0.5f;
			bool nearEdge = false;
			if (m_loc.X < border + near) { m_vel.X = MathF.Max (MathF.Abs (m_vel.X), minSpeed); nearEdge = true; }
			else if (m_loc.X > m_regionX - border - near) { m_vel.X = -MathF.Max (MathF.Abs (m_vel.X), minSpeed); nearEdge = true; }
			if (m_loc.Y < border + near) { m_vel.Y = MathF.Max (MathF.Abs (m_vel.Y), minSpeed); nearEdge = true; }
			else if (m_loc.Y > m_regionY - border - near) { m_vel.Y = -MathF.Max (MathF.Abs (m_vel.Y), minSpeed); nearEdge = true; }
			if (m_loc.Z < FlowMap.MinHeight + near) { m_vel.Z = MathF.Abs (m_vel.Z) + minSpeed * 0.5f; nearEdge = true; }
			else if (m_loc.Z > m_regionZ - near) { m_vel.Z = -MathF.Abs (m_vel.Z) - minSpeed * 0.5f; nearEdge = true; }
			if (!nearEdge) {
				m_vel.X = -m_vel.X;
				m_vel.Y = -m_vel.Y;
			}
		}

		private bool TrySwerve (Vector3 direction, float speed)
		{
			direction = Vector3.Normalize (in direction);
			Vector3 inFront = m_loc + direction * m_model.Tolerance;
			if (m_flowMap.WouldHitObstacle (m_loc, inFront))
				return false;
			m_vel = direction * speed;
			return true;
		}

		/// <summary>
		/// Separate ourselves from the specified birds.
		/// keeps us a respectable distance from our closest neighbours whilst still 
		/// being part of our local flock
		/// </summary>
		/// <param name='birds'>
		/// Birds. all the birds in the scene
		/// </param>
		Vector3 Separate (List<Bird> birds)
		{
			Vector3 steer = new (0, 0, 0);
			int count = 0;
			// For every bird in the system, check if it's too close
			foreach (Bird other in birds) {
				float d = Vector3.Distance (m_loc, other.Location);
				// If the distance is greater than 0 and less than an arbitrary amount (0 when you are yourself)
				if ((d > 0) && (d < m_model.DesiredSeparation)) {
					// Calculate vector pointing away from neighbor
					Vector3 diff = Vector3.Subtract (m_loc, other.Location);
					diff.Normalize ();
					diff = Vector3.Divide (diff, d);
					steer = Vector3.Add (steer, diff);			
					count++;            // Keep track of how many
				}
			}
			// Average -- divide by how many
			if (count > 0) {
				steer /= (float)count;
			}

			// As long as the vector is greater than 0
			if (steer.Length () > 0) {
				// Implement Reynolds: Steering = Desired - Velocity
				steer.Normalize ();
				steer *= m_model.MaxSpeed;
				steer -= m_vel;
				//steer.limit(maxforce);
				steer = BirdsUtil.Limit (steer, m_model.MaxForce);
			}
			return steer;
		}

		/// <summary>
		/// Align our bird within the flock.
		/// For every nearby bird in the system, calculate the average velocity
		/// and move us towards that - this keeps us moving with the flock.
		/// </summary>
		/// <param name='birds'>
		/// Birds. all the birds in the scene - we only really care about those in the neighbourdist
		/// </param>
		Vector3 Align (List<Bird> birds)
		{
			Vector3 steer = new (0, 0, 0);
			int count = 0;
			foreach (Bird other in birds) {
				float d = Vector3.Distance (m_loc, other.Location);
				if ((d > 0) && (d < m_model.NeighbourDistance)) {
					steer += other.Velocity;
					count++;
				}
			}
			if (count > 0) {
				steer /= (float)count;
			}

			// As long as the vector is greater than 0
			
			if (steer.Length () > 0) {
				// Implement Reynolds: Steering = Desired - Velocity
				steer.Normalize ();
				steer *= m_model.MaxSpeed;
				steer -= m_vel;
				//steer.limit(maxforce);
				steer = BirdsUtil.Limit (steer, m_model.MaxForce);
				
			}
			return steer;
		}

		/// <summary>
		/// MAintain the cohesion of our local flock
		/// For the average location (i.e. center) of all nearby birds, calculate our steering vector towards that location
		/// </summary>
		/// <param name='birds'>
		/// Birds. the birds in the scene
		/// </param>
		Vector3 Cohesion (List<Bird> birds)
		{
    
			Vector3 sum = Vector3.Zero;   // Start with empty vector to accumulate all locations
			int count = 0;
			
			foreach (Bird other in birds) {
				float d = Vector3.Distance (m_loc, other.Location);
				if ((d > 0) && (d < m_model.NeighbourDistance)) {
					sum += other.Location; // Add location
					count++;
				}
			}
			if (count > 0) {
				sum /= (float)count;
				return Steer (sum, false);  // Steer towards the location
			}
			return sum;
		}
	}
}


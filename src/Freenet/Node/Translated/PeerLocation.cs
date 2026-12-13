using Freenet.Keys;
using Freenet.Node;
using Freenet.Client;
using Freenet.Client.Events;
using Freenet.Support.Api;
using Freenet.Support.IO;
using Freenet.Support.Mathematics;
using Freenet.Support.Transport.IP;
using Freenet.Store;
using Freenet.Crypt;
using Freenet.Client.Async;
using Freenet.IO;
using Freenet.IO.Comm;
using Freenet.IO.Xfer;
using Freenet.Config;
using Freenet.L10n;
using Freenet.Node.UserAlerts;
using Freenet.Node.Stats;
using Freenet.Node.Probe;
using Freenet.Client.Filter;
using Freenet.Store.Caching;
using Freenet.Pluginmanager;
using Freenet.Node.Diagnostics;
using Freenet.Node.Diagnostics.Threads;
using Freenet.Clients.Http;
using Freenet.Clients.Fcp;
using Freenet.Node.Updater;
using Freenet.Clients.Http.Bookmark;
using Freenet.Clients.Http.Wizardsteps;
using Freenet.Support.Compress;
using Freenet.Crypt.Ciphers;
using Freenet.Store.SaltedHash;
using Freenet.Clients.Http.Complexhtmlnodes;
using Freenet.Support.Transport.IP;
using Freenet.Store.Caching;
using Freenet.Clients.Http.Updateableelements;
using Freenet.Clients.Http.Ajaxpush;
using Freenet.Clients.Http.Geoip;
using Freenet.Clients.Http.Utils;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Node;

public partial class PeerLocation {
	
	/** Current location in the keyspace, or -1 if it is unknown */
	private double currentLocation;
	/** Current sorted array of locations of our peer's peers. Must not be modified,
	 may only be replaced entirely. */
	private double[] currentPeersLocation;
	/** Time the location was set */
	private long locSetTime;

	internal PeerLocation(string locationString) {
		currentLocation = Location.GetLocation(locationString);
		locSetTime = Java.CurrentTimeMillis();
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public override string ToString() {
		return JavaString.ValueOf(currentLocation);
	}

	/** Should only be called in the constructor */
	public virtual void SetPeerLocations(string[] peerLocationsString) {
		if(peerLocationsString != null) {
			double[] peerLocations = new double[peerLocationsString.Length];
			for(int i = 0; i < peerLocationsString.Length; i++)
				peerLocations[i] = Location.GetLocation(peerLocationsString[i]);
			UpdateLocation(currentLocation, peerLocations);
		}
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual double GetLocation() {
		return currentLocation;
	}

	/** Returns an array copy of locations of our peer's peers, or null if we don't have them. */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual double[] GetPeersLocationArray() {
		if (currentPeersLocation == null) {
			return null;
		}
		return JavaArrays.CopyOf(currentPeersLocation, currentPeersLocation.Length);
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual long GetLocationSetTime() {
		return locSetTime;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool IsValidLocation() {
		return Location.IsValid(currentLocation);
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual int GetDegree() {
		if (currentPeersLocation == null) return 0;
		return currentPeersLocation.Length;
	}

	internal virtual bool UpdateLocation(double newLoc, double[] newLocs) {
		if (!Location.IsValid(newLoc)) {
			Logger.Error(this, "Invalid location update for " + this+ " ("+newLoc+')', new Exception("error"));
			// Ignore it
			return false;
		}

		double[] newPeersLocation = new double[newLocs.Length];
		for (int i = 0; i < newLocs.Length; i++) {
			double loc = newLocs[i];
			if (!Location.IsValid(loc)) {
				Logger.Error(this, "Invalid location update for " + this + " (" + loc + ")", new Exception("error"));
				// Ignore it
				return false;
			}
			newPeersLocation[i] = loc;
		}
		
		JavaArrays.Sort(newPeersLocation);
		bool anythingChanged = false;

		lock (this) {
			if (!Location.Equals(currentLocation, newLoc) || currentPeersLocation == null) {
				anythingChanged = true;
			}
			if (!anythingChanged) {
				anythingChanged = currentPeersLocation.Length != newPeersLocation.Length;
			}
			if (!anythingChanged) {
				for (int i = 0; i < currentPeersLocation.Length; i++) {
					if (!Location.Equals(currentPeersLocation[i], newPeersLocation[i])) {
						anythingChanged = true;
						break;
					}
				}
			}
			currentLocation = newLoc;
			currentPeersLocation = newPeersLocation;
			locSetTime = Java.CurrentTimeMillis();
		}
		return anythingChanged;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual double SetLocation(double newLoc) {
		double oldLoc = currentLocation;
		if(!Location.Equals(newLoc, currentLocation)) {
			currentLocation = newLoc;
			locSetTime = Java.CurrentTimeMillis();
		}
		return oldLoc;
	}

	/**
	 * Finds the position of the first element in the sorted list greater than the given element,
	 * or -1 if none.
	 * This is a binary search of logarithmic complexity.
	 */
	private static int FindFirstGreater(double[] elems, double x) {
		int low = 0;
		int high = elems.Length;
		int mid;
		if (elems[high - 1] <= x) {
			return -1;
		}
		while (low != high) {
			mid = low + (high - low) / 2;
			if (elems[mid] > x) {
				high = mid;
			} else {
				low = mid + 1;
			}
		}
		return low;
	}

	/**
	 * Finds the position of the closest location in the sorted list of locations.
	 * This is a binary search of logarithmic complexity.
	 */
	internal static int FindClosestLocation(double[] locs, double l) {
		; // Assert(locs.Length > 0)
		if (locs.Length == 1) {
			return 0;
		}
		int firstGreater = FindFirstGreater(locs, l);
		int left;
		int right;
		if (firstGreater == -1 || firstGreater == 0) {
			// All locations are greater, or all locations are smaller.
			// Closest location must be either smallest or greatest location.
			left = locs.Length - 1;
			right = 0;
		} else {
			left = firstGreater - 1;
			right = firstGreater;
		}
		if (Location.Distance(l, locs[left]) <= Location.Distance(l, locs[right])) {
			return left;
		}
		return right;
	}

	/**
	 * Finds the closest non-excluded peer in O(log n + m) time, where n is the number of peers and
	 * m the number of exclusions.
	 * @param exclude the set of locations to exclude, may be null
	 * @return the closest non-excluded peer's location, or NaN if none is found
	 */
	public virtual double GetClosestPeerLocation(double l, ISet<double> exclude) {
		double[] locs;
		lock (this) {
			locs = currentPeersLocation;
		}
		if (locs == null || locs.Length == 0) {
			return Double.NaN;
		}
		int closest = FindClosestLocation(locs, l);
		if (exclude == null || !exclude.JContains(locs[closest])) {
			return locs[closest];
		}

		int left = (closest == 0) ? (locs.Length - 1) : (closest - 1);
		int right = (closest == locs.Length - 1) ? 0 : (closest + 1);
		double leftDist = Location.Distance(l, locs[left]);
		double rightDist = Location.Distance(l, locs[right]);
		// Iterate over at most m closest peers
		while (left != right) {
			if (leftDist <= rightDist) {
				double loc = locs[left];
				if (!exclude.JContains(loc)) {
					return loc;
				}
				left = (left == 0) ? (locs.Length - 1) : (left - 1);
				leftDist = Location.Distance(l, locs[left]);
			} else {
				double loc = locs[right];
				if (!exclude.JContains(loc)) {
					return loc;
				}
				right = (right == locs.Length - 1) ? 0 : (right + 1);
				rightDist = Location.Distance(l, locs[right]);
			}
		}
		double loc_1 = locs[left];
		if (!exclude.JContains(loc_1)) {
			return loc_1;
		}
		return Double.NaN;
	}
}

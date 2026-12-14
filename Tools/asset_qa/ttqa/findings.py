"""A finding is one line of a QA report.

severity   fail  - blocks approval          warn - should be fixed or knowingly accepted
           info  - measured, no action      eyes - cannot be judged by code: Mark or Claude has to look
detect     objective - exact, from the data          heuristic - an estimate that can be wrong
           visual    - needs a person looking at a render
look_risk  what fixing it does to the approved look:
           none - invisible      low - barely visible      high - changes the look: ask Mark before doing it
"""

ORDER = {"fail": 0, "warn": 1, "eyes": 2, "info": 3}


def finding(id, severity, title, measured=None, limit=None, detect="objective", fix="", look_risk="none", area="geometry"):
	return dict(id=id, severity=severity, title=title, measured=measured, limit=limit, detect=detect, fix=fix,
				look_risk=look_risk, area=area)


class Collector:
	"""What a check writes into: measured numbers and findings."""

	def __init__(self, profile):
		self.profile = profile
		self.metrics = {}
		self.findings = []
		self.vertex_scores = {}     # name -> per-vertex 0..1 array, painted as a heatmap by the Blender side

	def m(self, key, value):
		if hasattr(value, "item"):
			value = value.item()
		if isinstance(value, float):
			value = round(value, 5)
		self.metrics[key] = value
		return value

	def add(self, *a, **k):
		self.findings.append(finding(*a, **k))

	def limit(self, id, value, key, title, area, fix="", look_risk="none", detect="objective", over="fail", fmt="{}"):
		"""Record `value` and raise a finding when it is over profile[key] (a missing or null key means no limit)."""
		lim = self.profile.get(key)
		if lim is None or value is None:
			return
		if value > lim:
			self.add(id, over, title, fmt.format(value), "<= " + fmt.format(lim), detect, fix, look_risk, area)

	def worst(self):
		return min((ORDER[f["severity"]] for f in self.findings if f["severity"] in ("fail", "warn")), default=9)

	def verdict(self):
		w = self.worst()
		return "FAIL" if w == 0 else "WARN" if w == 1 else "PASS"

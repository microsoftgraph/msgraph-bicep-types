package graph.quickstart_require_application_owner["1.0.0"]

# Verified by evaluatePolicy; not deployed.

__metadata__ := {
  "title": "Require an initial application owner",
  "description": "Require at least one owner on application creation.",
  "selector": {
    "resourceName": "microsoft.graph.application",
    "operations": ["create"],
  },
}

default deny := {"result": false, "reasons": []}

valid_owners if {
  owners := object.get(input.resource, "owners@odata.bind", null)
  is_array(owners)
  count(owners) >= 1
}

deny := {"result": true, "reasons": ["Add at least one owner when creating the application."]} if {
  not valid_owners
}

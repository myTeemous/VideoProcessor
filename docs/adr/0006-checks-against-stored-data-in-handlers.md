# Checks against stored data run in the handler, not in validators

FluentValidation validators only check the request on its own: required fields, ranges, allowed values. They run in the endpoint filter before the handler. Checks that compare the request with stored data run in the handler instead. Examples are a thumbnail timestamp within the Video's duration, a Trim end within the duration, a Resize height no larger than the source and Audio extraction needing an audio stream. The handler loads the Video for the current User and returns 404 if there is none, then 409 if it isn't Ready, and only then compares the request with the Video. A failed comparison returns `Error.Validation(code, message, field)`. The endpoint maps an `Error` that names a field to the same 400 ValidationProblem a validator produces, keyed by the field's JSON name, so clients can't tell which of the two found the problem. A request with no fields, such as Audio extraction's, keys the error by `video`, so its 400 still has that shape.

The spec fixes the order of responses: a missing or other-User Video is 404, not a validation error, and a Video that isn't Ready is 409. A validator runs before the handler, so it would have to load the Video and return 404 and 409 itself, which are not validation results. Otherwise it would compare the request with a Video the User can't see, or with a Video that has no metadata yet. Doing the check in the handler also loads the Video once, not twice.

## Considered Options

- **Async FluentValidation validators that load the Video**: the validator needs the route id and the User id, which aren't in the request body. It loads the Video a second time, or stashes it in `HttpContext` for the handler. And it has to return 404 and 409 through a mechanism built for 400s.
- **Putting the Video id and User id into the request record**: adds fields that are not part of the request contract and still leaves 404 and 409 coming out of a validator.
- **Returning a plain 400 problem (no field) from the handler**: simpler, but the client gets a different error shape for the same kind of mistake depending on where it was caught.

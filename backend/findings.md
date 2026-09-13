## 1. REPRODUCE AND CAPTURE
- **Network Request**: Yes, a `POST` request to `/courses/:id/assignments` is made and appears in the network.
- **Status Code**: `400 Bad Request`
- **Request Payload**: `{"title":"Test Assignment","description":"","due_date":"2026-09-04T23:59:59.999Z"}`
- **Response Body**: `{"error":"VALIDATION_ERROR","message":"\"description\" is not allowed to be empty"}`
- **Console Errors**: No unhandled promise rejection or JS crashes in the console (because Redux catches it), but the Axios error object logs implicitly depending on Redux logger.
- **Backend Log**: The server logs exactly this:
  `2026-09-03T13:17:20.450Z info: [45dcc61b-895e-4547-9ca6-5014410a7f00] Incoming request {"method":"POST","url":"/courses/1/assignments"}`
  `2026-09-03T13:17:20.455Z error: [45dcc61b-895e-4547-9ca6-5014410a7f00] "description" is not allowed to be empty {"stack": ...}`

## 2. CHECK THE PAYLOAD SHAPE
- The `due_date` field in the payload is successfully formatted as a full ISO datetime: `"2026-09-04T23:59:59.999Z"`. 
- The timezone fix in `CourseDetail.jsx` (`formattedDate = `${formattedDate}T23:59:59.999Z``) is on the active execution path and successfully applies to the outgoing payload before dispatching.

## 3. CHECK WHETHER THE ERROR IS BEING SWALLOWED
- **The error is entirely swallowed**. The user receives no feedback.
- **Why**: 
  1. In `CourseDetail.jsx`'s `handleCreate`, the Redux dispatch `await dispatch(createAssignment(...))` doesn't use `.unwrap()`. As a result, the Promise resolves successfully regardless of whether the thunk succeeded or rejected.
  2. Because the `await` immediately resolves, the code blindly proceeds to `setShowCreateModal(false)` (closing the modal) and clears the form state.
  3. In `store/assignmentSlice.js`, there is no `builder.addCase(createAssignment.rejected)` handler. The rejection doesn't even make it into the Redux store's `state.error`, so the component state remains totally unaware.

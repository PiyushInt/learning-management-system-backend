import Joi from 'joi';

export const createAssignmentSchema = Joi.object({
    title: Joi.string().min(3).required(),
    description: Joi.string().allow('').optional(),
    due_date: Joi.date().iso().required().greater('now')
}).options({ stripUnknown: false, allowUnknown: false });
